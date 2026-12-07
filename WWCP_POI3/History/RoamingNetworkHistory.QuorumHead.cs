/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of WWCP POI <https://github.com/OpenChargingCloud/WWCP_POI>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Quorum-anchored head selection and certified operator attestation verification (SPECIFICATION.md, sections 5.3, 7,
    /// 8.5 and 10.6): prevents a conflicting side branch without RNO quorum backing from displacing a quorum-backed head
    /// solely by higher revision.
    /// </summary>
    public sealed partial class RoamingNetworkHistory
    {

        #region VerifyCertifiedOperatorAttestation(Attestation)

        /// <summary>
        /// Verify a root attestation in the role <c>roamingNetworkOperator</c> against the certified signing keys (or
        /// <c>signingKeys</c> where no certificates are named) of the operator in the version of the attested commit.
        /// Suitable as <see cref="POI_API.VerifyAttestation"/> and <see cref="RoamingNetworkPeerOptions.VerifyAttestation"/>.
        /// </summary>
        public Boolean VerifyCertifiedOperatorAttestation(RoamingNetworkAttestation Attestation)
        {

            if (Attestation is null                                                     ||
                Attestation.RoamingNetworkId != RoamingNetworkId                        ||
                Attestation.Subject is not null                                         ||
                Attestation.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
            {
                return false;
            }

            var view = View;

            if (!view.TryGetCommit(Attestation.CommitId, out var commit) ||
                !TryGetVersion(view, Attestation.CommitId, out var version, out _) ||
                version.Operator is not RoamingNetworkOperator op)
            {
                return false;
            }

            if (!commit.ETags.Any(eTag => eTag.Format == ETagFormat.EffectiveTree && eTag.Equals(Attestation.ETag)))
                return false;

            var keys = OperatorPartySigningKeys(op);
            var key  = keys.FirstOrDefault(candidate => candidate.Id == Attestation.KeyId);

            return key is not null                                    &&
                   key.MaySign(POIKeyUsages.Party)                    &&
                   key.IsValidAt(Attestation.SignedAt)                &&
                   Attestation.VerifySignature(key.Key, key.Id, out _);

        }

        #endregion

        #region QuorumAnchoredRevision(CommitId, At = null) / ReevaluateHead(At = null)

        /// <summary>
        /// The quorum-anchored revision of the given commit at <paramref name="At"/> (now by default): the highest
        /// <see cref="RoamingNetworkCommit.Revision"/> among <paramref name="CommitId"/> and its ancestors that is vouched
        /// for by <c>minConsensus</c> distinct RNO holders via commit signatures, checkpoint signatures, or root
        /// attestations valid at <paramref name="At"/> (SPECIFICATION.md, section 5.3); <c>null</c> when none is.
        /// </summary>
        public Int64? QuorumAnchoredRevision(RoamingNetworkCommit_Id  CommitId,
                                             DateTimeOffset?          At   = null)
        {

            lock (historyLock)
            {

                if (!commitIndex.ContainsKey(CommitId))
                    return null;

                return QuorumAnchoredRevisionOf(CommitId, At ?? Timestamp.Now);

            }

        }

        /// <summary>
        /// Re-evaluate which tip leads as <see cref="Head"/> at <paramref name="At"/> (now by default), e.g. after root
        /// attestations were added or expired (SPECIFICATION.md, section 5.3).
        /// </summary>
        public void ReevaluateHead(DateTimeOffset? At = null)
        {
            lock (historyLock)
            {
                ReevaluateHeadLocked(At ?? Timestamp.Now);
            }
        }

        #endregion


        #region (private) Quorum-backed commit & tip ordering helpers

        private static IReadOnlyList<POIPublicKey> OperatorPartySigningKeys(RoamingNetworkOperator Operator)

            => Operator.SigningKeyCertificates.Length > 0
                   ? [ .. Operator.SigningKeyCertificates.Select(cert => cert.SigningKey) ]
                   : Operator.SigningKeys;

        private static Int32 CompareQuorumRank(Int64? Left,
                                               Int64? Right)

            => (Left ?? -1L).CompareTo(Right ?? -1L);

        /// <summary>
        /// Highest revision among <paramref name="TipId"/> and its ancestors that is backed by the RNO quorum at
        /// <paramref name="At"/>; <c>null</c> when none is. Called with <c>historyLock</c> held.
        /// </summary>
        private Int64? QuorumAnchoredRevisionOf(RoamingNetworkCommit_Id  TipId,
                                                DateTimeOffset           At)
        {

            var orderedAncestors = Ancestors(TipId).
                                       Select           (commitId => commits[commitIndex[commitId]]).
                                       OrderByDescending(commit   => commit.Revision).
                                       ThenBy           (commit   => commit.Id.ToString(), StringComparer.Ordinal);

            foreach (var commit in orderedAncestors)
                if (IsCommitOperatorQuorumBacked(commit, At))
                    return (Int64) commit.Revision;

            return null;

        }

        private Boolean IsCommitOperatorQuorumBacked(RoamingNetworkCommit  Commit,
                                                     DateTimeOffset        At)
        {

            if (!TryGetVersion(Commit.Id, out var version, out _) ||
                version.Operator is not RoamingNetworkOperator op)
            {
                return false;
            }

            var keys = OperatorPartySigningKeys(op);

            if (keys.Count == 0)
                return false;

            var holders = new HashSet<String>(StringComparer.Ordinal);

            // 1. Valid RNO commit signatures on Commit.
            foreach (var signature in Commit.Signatures)
            {

                if (signature.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                    continue;

                if (keys.FirstOrDefault(candidate => candidate.Id == signature.KeyId) is not POIPublicKey key ||
                    !key.MaySign(POIKeyUsages.Party)                                                          ||
                    !key.IsValidAt(signature.SignedAt)                                                        ||
                    CoveredError(Commit, [ signature ]) is not null                                           ||
                    !Commit.VerifySignature(signature, key.Key, key.Id, out _))
                {
                    continue;
                }

                holders.Add(key.HolderOrUnnamed);

                if (holders.Count >= op.MinConsensus)
                    return true;

            }

            // 2. Valid RNO signatures on any held checkpoint of Commit.
            foreach (var checkpoint in checkpoints)
            {

                if (checkpoint.CommitId != Commit.Id)
                    continue;

                foreach (var signature in checkpoint.Signatures)
                {

                    if (signature.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                        continue;

                    if (keys.FirstOrDefault(candidate => candidate.Id == signature.KeyId) is not POIPublicKey key ||
                        !key.MaySign(POIKeyUsages.Party)                                                          ||
                        !key.IsValidAt(signature.SignedAt)                                                        ||
                        !checkpoint.VerifySignature(signature, key.Key, key.Id, out _))
                    {
                        continue;
                    }

                    holders.Add(key.HolderOrUnnamed);

                    if (holders.Count >= op.MinConsensus)
                        return true;

                }

            }

            // 3. Valid RNO root attestations of Commit valid at At.
            foreach (var attestation in attestations)
            {

                if (attestation.CommitId != Commit.Id                                                   ||
                    attestation.Subject  is not null                                                    ||
                    attestation.Role     != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator   ||
                    !attestation.IsValidAt(At)                                                          ||
                    !Commit.ETags.Any(eTag => eTag.Format == ETagFormat.EffectiveTree && eTag.Equals(attestation.ETag)))
                {
                    continue;
                }

                if (keys.FirstOrDefault(candidate => candidate.Id == attestation.KeyId) is not POIPublicKey key ||
                    !key.MaySign(POIKeyUsages.Party)                                                            ||
                    !key.IsValidAt(attestation.SignedAt)                                                        ||
                    !key.IsValidAt(At)                                                                          ||
                    !attestation.VerifySignature(key.Key, key.Id, out _))
                {
                    continue;
                }

                holders.Add(key.HolderOrUnnamed);

                if (holders.Count >= op.MinConsensus)
                    return true;

            }

            return false;

        }

        private void SortTipsLocked(DateTimeOffset At)
        {

            if (tips.Count <= 1)
                return;

            var ranks = new Dictionary<RoamingNetworkCommit_Id, Int64?>(tips.Count);

            foreach (var tip in tips)
                ranks[tip] = QuorumAnchoredRevisionOf(tip, At);

            tips.Sort((tip1, tip2) => {
                if (tip1 == tip2)
                    return 0;

                var quorumComparison = CompareQuorumRank(ranks[tip2], ranks[tip1]);
                if (quorumComparison != 0)
                    return quorumComparison;

                return IsCanonicalOrder(commits[commitIndex[tip1]], commits[commitIndex[tip2]]) ? -1 : 1;
            });

        }

        private void ReevaluateHeadLocked(DateTimeOffset At)
        {

            if (tips.Count <= 1)
                return;

            var beforeFirst = tips[0];

            SortTipsLocked(At);

            if (tips[0] == beforeFirst)
                return;

            PublishTips();

            var newHead = new RoamingNetworkHead(commits[commitIndex[tips[0]]], VersionOf(tips[0]));

            if (newHead.Commit.Id != Head.Commit.Id)
            {
                Volatile.Write(ref head, newHead);
                RuntimeStatus.Attach(newHead.RoamingNetwork);
                UpdatePendingKeyStatementsForHead(newHead, At);
                AttestNewHead();
                Volatile.Write(ref attestedHead, newHead);
            }

        }

        /// <summary>
        /// Every commit held here that is <paramref name="RootId"/> or has all its parents in the set recursively.
        /// </summary>
        private HashSet<RoamingNetworkCommit_Id> DescendantsAndSelf(RoamingNetworkCommit_Id RootId)
        {

            var reachable = new HashSet<RoamingNetworkCommit_Id> { RootId };
            var changed   = true;

            while (changed)
            {
                changed = false;
                foreach (var commit in commits)
                    if (!reachable.Contains(commit.Id) &&
                        !commit.ParentIds.IsEmpty      &&
                        commit.ParentIds.All(reachable.Contains))
                    {
                        reachable.Add(commit.Id);
                        changed = true;
                    }
            }

            return reachable;

        }

        #endregion

    }

}

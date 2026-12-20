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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The attestations of a history and the proofs of its head (SPECIFICATION.md, sections 8.4 and 8.5): signed, short-lived
    /// statements of the effectiveTree ETags of the head, made here by the AttestationSigners whenever the head changes
    /// and again by RefreshAttestations(…), or taken from another server, e.g. of the roaming network operator; and proofs
    /// of charging stations of the head, made for the attestations of it.
    /// </summary>
    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        /// <summary>
        /// The most attestations a history keeps.
        /// </summary>
        public const Int32 MaxAttestations = 1000;

        private readonly List<RoamingNetworkAttestation>                                 attestations     = [];
        private readonly Lock                                                            treeLock         = new ();
        private readonly Dictionary<ETagHashAlgorithm, RoamingNetworkEffectiveTree>      effectiveTrees   = [];

        /// <summary>
        /// The head as far as it was attested here: set after the AttestationSigners signed a new head, or failed to.
        /// </summary>
        private          RoamingNetworkHead                                              attestedHead;

        /// <summary>
        /// The commit the AttestationSigners attested here last, by themselves or deliberately (TryAttest).
        /// </summary>
        private          RoamingNetworkCommit_Id?                                        selfAttestedCommit;

        private          TimeSpan                                                        attestationValidity  = RoamingNetworkAttestation.DefaultValidity;

        #endregion

        #region Properties

        /// <summary>
        /// The keys that attest the head here whenever it changes, e.g. the signing key of the roaming network operator.
        /// By themselves they attest only a head that follows the commit they attested here last, or one the RNO quorum
        /// ranks above it: a head that switched to a conflicting branch by its revision alone, e.g. one pushed by another
        /// server, they leave unattested, as long as no one attests it deliberately (TryAttest). Where nothing was attested
        /// here yet, e.g. after a restart, they leave a head unattested that another tip equals in its quorum rank.
        /// </summary>
        public ImmutableArray<RoamingNetworkCommitSigner>  AttestationSigners    { get; set; } = [];

        /// <summary>
        /// Whether an AttestationSigner attests only a head whose commit it signed, in its role: not by default. Where
        /// commits of other servers are taken, a server that vouches only for what it signed attests a head of theirs
        /// once it added its signature (TryAddSignatures), with the next RefreshAttestations.
        /// </summary>
        public Boolean                                     AttestOnlySignedHeads    { get; set; }

        /// <summary>
        /// How long an attestation made here is valid: 15 minutes by default, RoamingNetworkAttestation.MaxValidity at most.
        /// </summary>
        public TimeSpan                                    AttestationValidity
        {
            get => attestationValidity;
            set => attestationValidity = value > TimeSpan.Zero && value <= RoamingNetworkAttestation.MaxValidity
                                             ? value
                                             : throw new ArgumentOutOfRangeException(nameof(AttestationValidity), value, $"An attestation is valid for some time, {RoamingNetworkAttestation.MaxValidity.TotalHours.ToString(System.Globalization.CultureInfo.InvariantCulture)} hours at most.");
        }

        /// <summary>
        /// How old the newest attestation of a signer may be before RefreshAttestations(…) attests the head again:
        /// 5 minutes by default.
        /// </summary>
        public TimeSpan                                    AttestationInterval   { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The attestations of the head valid now.
        /// </summary>
        public IReadOnlyList<RoamingNetworkAttestation>    Attestations
            => CurrentAttestations();

        #endregion

        #region Events

        /// <summary>
        /// Called for every attestation this history takes, made here or taken from another server,
        /// while the history is locked: return quickly and do not change the history from there.
        /// </summary>
        public event OnRoamingNetworkAttestationDelegate?  OnAttestation;

        #endregion


        #region CurrentAttestations(At = null)

        /// <summary>
        /// The attestations of the head valid at the given time, now by default, in the order they were taken.
        /// </summary>
        /// <param name="At">When they must be valid, now by default.</param>
        public IReadOnlyList<RoamingNetworkAttestation> CurrentAttestations(DateTimeOffset? At = null)

            => AttestedHead(At).Attestations;

        #endregion

        #region TryAttest(out Attestations, out ErrorResponse, At = null)

        /// <summary>
        /// Attest the head with every AttestationSigner, one attestation per effectiveTree ETag of its version.
        /// </summary>
        /// <param name="Attestations">The new attestations.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When they are signed, now by default.</param>
        public Boolean TryAttest([NotNullWhen(true)]  out IReadOnlyList<RoamingNetworkAttestation>?  Attestations,
                                 [NotNullWhen(false)] out String?                                    ErrorResponse,
                                 DateTimeOffset?                                                     At   = null)
        {

            Attestations = null;

            var signers = AttestationSigners;

            if (signers.IsDefaultOrEmpty)
            {
                ErrorResponse = "This history has no attestation signers!";
                return false;
            }

            lock (historyLock)
            {

                try
                {
                    Attestations   = AttestHead(signers, At ?? Timestamp.Now);
                    ErrorResponse  = null;
                    return true;
                }
                catch (Exception e)
                {
                    ErrorResponse  = "The head can not be attested: " + e.Message;
                    return false;
                }

            }

        }

        #endregion

        #region RefreshAttestations(At = null)

        /// <summary>
        /// Attest the head again with every AttestationSigner whose newest attestation of it is older than the
        /// AttestationInterval, or that has none: call it regularly, e.g. every minute, so that the head stays attested
        /// without new commits as well. A head the signers do not attest by themselves stays unattested (AttestationSigners).
        /// </summary>
        /// <param name="At">The time, now by default.</param>
        /// <returns>The new attestations.</returns>
        public IReadOnlyList<RoamingNetworkAttestation> RefreshAttestations(DateTimeOffset? At = null)
        {

            var at = At ?? Timestamp.Now;

            lock (historyLock)
            {

                var stale = AttestationSigners.IsDefaultOrEmpty
                                ? []
                                : AttestationSigners.Where(signer => !attestations.Any(attestation => attestation.CommitId == head.Commit.Id  &&
                                                                                                      attestation.KeyId    == signer.KeyId    &&
                                                                                                      attestation.Role     == signer.Role     &&
                                                                                                      attestation.IsValidAt(at)               &&
                                                                                                      at - attestation.SignedAt < AttestationInterval)).
                                                     ToImmutableArray();

                return stale.IsEmpty || !MayAttestHeadByThemselves(at)
                           ? []
                           : AttestHead(stale, at);

            }

        }

        #endregion

        #region TryAddAttestation(Attestation, VerifyAttestation, out ErrorResponse, At = null)

        /// <summary>
        /// Take an attestation of another server, e.g. of the roaming network operator, of a commit this history holds:
        /// its effectiveTree ETag must be one of the version of the commit, and its signature verified by the given
        /// delegate with a trusted key. One taken before is taken again without error.
        /// </summary>
        /// <param name="Attestation">The attestation.</param>
        /// <param name="VerifyAttestation">Verifies its signature with a trusted key.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When it must be valid, now by default.</param>
        public Boolean TryAddAttestation(RoamingNetworkAttestation         Attestation,
                                         VerifyAttestationDelegate         VerifyAttestation,
                                         [NotNullWhen(false)] out String?  ErrorResponse,
                                         DateTimeOffset?                   At   = null)
        {

            if (Attestation.RoamingNetworkId != RoamingNetworkId)
            {
                ErrorResponse = $"The attestation is of the roaming network '{Attestation.RoamingNetworkId}', not of '{RoamingNetworkId}'!";
                return false;
            }

            if (SignatureAlgorithmError(Attestation.Algorithm, "the attestation") is String algorithmError)
            {
                ErrorResponse = algorithmError;
                return false;
            }

            var at = At ?? Timestamp.Now;

            if (at > Attestation.ValidUntil)
            {
                ErrorResponse = "The attestation is no longer valid!";
                return false;
            }

            // Signed by another server, whose clock may run a little ahead of this one, as for change sets: it counts once
            // it was signed (IsValidAt).
            if (Attestation.SignedAt > at + MaxClockSkew)
            {
                ErrorResponse = $"The attestation was signed at {Attestation.SignedAt.ToISO8601()}, later than now, {at.ToISO8601()}!";
                return false;
            }

            if (!VerifyAttestation(Attestation))
            {
                ErrorResponse = "The signature of the attestation is not one of a trusted key!";
                return false;
            }

            lock (historyLock)
            {

                if (!commitIndex.TryGetValue(Attestation.CommitId, out var index))
                {
                    ErrorResponse = $"The commit '{Attestation.CommitId}' of the attestation is unknown here!";
                    return false;
                }

                var commit = commits[index];

                if (commit.Revision != Attestation.Revision)
                {
                    ErrorResponse = $"The commit '{commit.Id}' has the revision {commit.Revision}, not {Attestation.Revision}!";
                    return false;
                }

                // The ETags of the commit tell it.
                var eTag = commit.ETags.FirstOrDefault(eTag => eTag.Format == ETagFormat.EffectiveTree && eTag.HashAlgorithm == Attestation.ETag.HashAlgorithm);

                if (!eTag.IsValid || !eTag.Equals(Attestation.ETag))
                {
                    ErrorResponse = $"The version of the commit '{commit.Id}' does not have the ETag {Attestation.ETag}!";
                    return false;
                }

                if (Attestation.Subject is not null)
                {
                    ErrorResponse = "Attestations of single entities are not taken by a history!";
                    return false;
                }

                if (!attestations.Any(Attestation.AttestsTheSameAs))
                    TakeAttestation(Attestation, at);

            }

            ErrorResponse = null;
            return true;

        }

        #endregion


        #region TryGetChargingStationProof(ChargingStationId, out Proof, out ErrorResponse, HashAlgorithm = null, At = null)

        /// <summary>
        /// Try to make the proof of the given charging station of the head (SPECIFICATION.md, section 8.4), with the tree of
        /// the given hash algorithm, the first one of the roaming network by default, for the attestations of the head valid
        /// at the given time. The tree of the head is kept until the head changes.
        /// </summary>
        /// <param name="ChargingStationId">The identification of a charging station.</param>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="HashAlgorithm">One of the tree hash algorithms of the roaming network, its first one by default.</param>
        /// <param name="At">When the attestations must be valid, now by default.</param>
        public Boolean TryGetChargingStationProof(ChargingStation_Id                             ChargingStationId,
                                                  [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                                  [NotNullWhen(false)] out String?               ErrorResponse,
                                                  ETagHashAlgorithm?                             HashAlgorithm                 = null,
                                                  DateTimeOffset?                                At                            = null,
                                                  IEnumerable<ConformityAssessmentBody_Id>?      ConformityAssessmentBodyIds   = null,
                                                  IEnumerable<CalibrationLaboratory_Id>?         CalibrationLaboratoryIds      = null)
        {

            Proof = null;

            var (head, attestations) = AttestedHead(At);

            if (!TryGetEffectiveTree(head.RoamingNetwork, HashAlgorithm, out var tree, out ErrorResponse))
                return false;

            return tree.TryGetChargingStationProof(ChargingStationId,
                                                   out Proof,
                                                   out ErrorResponse,
                                                   head.Commit.Id,
                                                   head.Commit.Revision,
                                                   attestations,
                                                   ConformityAssessmentBodyIds,
                                                   CalibrationLaboratoryIds);

        }

        #endregion

        #region TryGetChargingStationProof(EVSEId,            out Proof, out ErrorResponse, HashAlgorithm = null, At = null)

        /// <summary>
        /// Try to make the proof of the charging station of the given EVSE of the head.
        /// </summary>
        /// <param name="EVSEId">The identification of an EVSE.</param>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="HashAlgorithm">One of the tree hash algorithms of the roaming network, its first one by default.</param>
        /// <param name="At">When the attestations must be valid, now by default.</param>
        public Boolean TryGetChargingStationProof(EVSE_Id                                        EVSEId,
                                                  [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                                  [NotNullWhen(false)] out String?               ErrorResponse,
                                                  ETagHashAlgorithm?                             HashAlgorithm                 = null,
                                                  DateTimeOffset?                                At                            = null,
                                                  IEnumerable<ConformityAssessmentBody_Id>?      ConformityAssessmentBodyIds   = null,
                                                  IEnumerable<CalibrationLaboratory_Id>?         CalibrationLaboratoryIds      = null)
        {

            Proof = null;

            var (head, attestations) = AttestedHead(At);

            if (!TryGetEffectiveTree(head.RoamingNetwork, HashAlgorithm, out var tree, out ErrorResponse))
                return false;

            return tree.TryGetChargingStationProof(EVSEId,
                                                   out Proof,
                                                   out ErrorResponse,
                                                   head.Commit.Id,
                                                   head.Commit.Revision,
                                                   attestations,
                                                   ConformityAssessmentBodyIds,
                                                   CalibrationLaboratoryIds);

        }

        #endregion

        #region TryGetOfferProof(EVSEId, out Proof, out ErrorResponse, EMobilityProviderId = null, HashAlgorithm = null, At = null)

        /// <summary>
        /// Try to make the offer proof of the given EVSE of the head (SPECIFICATION.md, sections 8.4 and 14.7), optionally
        /// including the offers of an e-mobility provider, with the tree of the given hash algorithm, the first one of the
        /// roaming network by default, for the attestations of the head valid at the given time.
        /// </summary>
        /// <param name="EVSEId">The identification of an EVSE.</param>
        /// <param name="Proof">The offer proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="EMobilityProviderId">An optional e-mobility provider whose offers at the EVSE are proved as well.</param>
        /// <param name="HashAlgorithm">One of the tree hash algorithms of the roaming network, its first one by default.</param>
        /// <param name="At">When the attestations must be valid, now by default.</param>
        public Boolean TryGetOfferProof(EVSE_Id                                        EVSEId,
                                        [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                        [NotNullWhen(false)] out String?               ErrorResponse,
                                        EMobilityProvider_Id?                          EMobilityProviderId   = null,
                                        ETagHashAlgorithm?                             HashAlgorithm         = null,
                                        DateTimeOffset?                                At                    = null)
        {

            Proof = null;

            var (head, attestations) = AttestedHead(At);

            if (!TryGetEffectiveTree(head.RoamingNetwork, HashAlgorithm, out var tree, out ErrorResponse))
                return false;

            return tree.TryGetOfferProof(EVSEId,
                                         out Proof,
                                         out ErrorResponse,
                                         EMobilityProviderId,
                                         head.Commit.Id,
                                         head.Commit.Revision,
                                         attestations);

        }

        #endregion

        #region TryGetAbsenceProof(Path, ChildArray, TargetIds, out Proof, out ErrorResponse, HashAlgorithm = null, At = null)

        /// <summary>
        /// Build an attested general proof of absence for <paramref name="TargetIds"/> in <paramref name="ChildArray"/>
        /// under <paramref name="Path"/> of the current head (SPECIFICATION.md, sections 8.4 and 14.12).
        /// </summary>
        public Boolean TryGetAbsenceProof(IReadOnlyList<AbsencePathStep>?                Path,
                                          String                                         ChildArray,
                                          IReadOnlyList<String>                          TargetIds,
                                          [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                          [NotNullWhen(false)] out String?               ErrorResponse,
                                          ETagHashAlgorithm?                             HashAlgorithm = null,
                                          DateTimeOffset?                                At            = null)
        {

            Proof = null;

            var (head, attestations) = AttestedHead(At);

            if (!TryGetEffectiveTree(head.RoamingNetwork, HashAlgorithm, out var tree, out ErrorResponse))
                return false;

            return tree.TryGetAbsenceProof(Path,
                                           ChildArray,
                                           TargetIds,
                                           out Proof,
                                           out ErrorResponse,
                                           head.Commit.Id,
                                           head.Commit.Revision,
                                           attestations);

        }

        #endregion

        #region TryGetRootProof(out Proof, out ErrorResponse, HashAlgorithm = null, Attestations = null, At = null)

        /// <summary>
        /// Try to make the proof of the root of the head alone (RoamingNetworkEffectiveTree.RootProof), with the tree of the
        /// given hash algorithm, the first one of the roaming network by default: for the given attestations of the head,
        /// e.g. those its snapshot came with, or for the attestations of the head valid at the given time.
        /// </summary>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="HashAlgorithm">One of the tree hash algorithms of the roaming network, its first one by default.</param>
        /// <param name="Attestations">The attestations of the head to embed, those of this history otherwise.</param>
        /// <param name="At">When the attestations of this history must be valid, now by default.</param>
        public Boolean TryGetRootProof([NotNullWhen(true)]  out RoamingNetworkProof?      Proof,
                                       [NotNullWhen(false)] out String?                   ErrorResponse,
                                       ETagHashAlgorithm?                                 HashAlgorithm   = null,
                                       IEnumerable<RoamingNetworkAttestation>?            Attestations    = null,
                                       DateTimeOffset?                                    At              = null)
        {

            Proof = null;

            var (head, attestations) = Attestations is null
                                           ? AttestedHead(At)
                                           : (Head, (IReadOnlyList<RoamingNetworkAttestation>) [ .. Attestations ]);

            if (!TryGetEffectiveTree(head.RoamingNetwork, HashAlgorithm, out var tree, out ErrorResponse))
                return false;

            Proof = tree.RootProof(head.Commit.Id,
                                   head.Commit.Revision,
                                   attestations);

            return true;

        }

        #endregion

        #region VerifyHead(TrustAnchor, out ErrorResponse, Attestations = null, At = null)

        /// <summary>
        /// Verify the head against the given trust anchor of its roaming network (SPECIFICATION.md, sections 8.6 and 10.5):
        /// its root, with the tree of one of the tree hash algorithms of the roaming network, must be attested in the role of
        /// the roaming network operator by signing keys of as many holders as the trust anchor and the key statement of the
        /// head require, each certified by a trusted identity key of its holder, as a proof is verified
        /// (RoamingNetworkProof.Verify(TrustAnchor, …)): by the given attestations of the head, e.g. those its snapshot came
        /// with, or by the attestations of this history, valid at the given time, now by default. So a history started from a
        /// snapshot of another server is one of the roaming network the trust anchor names, as its operator signed it, and
        /// not one a server made up naming the keys of the operator, which are public.
        /// </summary>
        /// <param name="TrustAnchor">The trust anchor of the roaming network.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="Attestations">The attestations of the head, those of this history otherwise.</param>
        /// <param name="At">When they must be valid, now by default.</param>
        public Boolean VerifyHead(RoamingNetworkTrustAnchor                TrustAnchor,
                                  [NotNullWhen(false)] out String?         ErrorResponse,
                                  IEnumerable<RoamingNetworkAttestation>?  Attestations   = null,
                                  DateTimeOffset?                          At             = null)

            => VerifyHead(TrustAnchor,
                          null,
                          out ErrorResponse,
                          Attestations,
                          At ?? Timestamp.Now);

        #endregion

        #region VerifyHead(TrustContext, out ErrorResponse, Attestations = null, At = null)

        /// <summary>
        /// Verify the head against the given trust context of its roaming network, which an app evaluated of the identity keys
        /// of a trust anchor it trusts locally (RoamingNetworkTrustContext): as VerifyHead(TrustAnchor, …) against a trust
        /// anchor pinning only those, as a proof is verified against it (RoamingNetworkProof.Verify(TrustContext, …)), at the
        /// time it was evaluated at.
        /// </summary>
        /// <param name="TrustContext">The trust context.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="Attestations">The attestations of the head, those of this history otherwise.</param>
        /// <param name="At">When they must be valid: the time the context was evaluated at, which it is by default.</param>
        public Boolean VerifyHead(RoamingNetworkTrustContext               TrustContext,
                                  [NotNullWhen(false)] out String?         ErrorResponse,
                                  IEnumerable<RoamingNetworkAttestation>?  Attestations   = null,
                                  DateTimeOffset?                          At             = null)
        {

            if (!TrustContext.TryGetEvaluationTime(At, out var at, out ErrorResponse))
                return false;

            return VerifyHead(null,
                              TrustContext,
                              out ErrorResponse,
                              Attestations,
                              at);

        }

        #endregion

        #region (private) VerifyHead(TrustAnchor, TrustContext, out ErrorResponse, Attestations, At)

        /// <summary>
        /// Verify the head as VerifyHead(TrustAnchor, …) or VerifyHead(TrustContext, …) does, whichever is given.
        /// </summary>
        private Boolean VerifyHead(RoamingNetworkTrustAnchor?               TrustAnchor,
                                   RoamingNetworkTrustContext?              TrustContext,
                                   [NotNullWhen(false)] out String?         ErrorResponse,
                                   IEnumerable<RoamingNetworkAttestation>?  Attestations,
                                   DateTimeOffset                           At)
        {

            var at            = At;
            var head          = Head;
            var attestations  = Attestations?.ToArray() ?? [ .. AttestationsOf(head.Commit.Id, at) ];

            ErrorResponse     = $"No attestation of the head '{head.Commit.Id}' of the roaming network '{head.RoamingNetwork.Id}' is given!";

            // With the tree of the hash algorithm of an attestation: one proof per tree hash algorithm the attestations name.
            foreach (var hashAlgorithm in head.RoamingNetwork.TreeHashAlgorithms.Where(hashAlgorithm => attestations.Any(attestation => attestation.ETag.HashAlgorithm == hashAlgorithm)))
            {

                if (!TryGetRootProof(out var proof, out ErrorResponse, hashAlgorithm, attestations))
                    return false;

                if (TrustContext is not null
                        ? proof.Verify(TrustContext, out _, out ErrorResponse, at)
                        : proof.Verify(TrustAnchor!, out _, out ErrorResponse, at))
                {
                    return true;
                }

            }

            return false;

        }

        #endregion


        #region (private) AttestHead(Signers, At)

        /// <summary>
        /// Attest the head with the given signers, while the history is locked: one attestation per effectiveTree ETag of
        /// its commit.
        /// </summary>
        private IReadOnlyList<RoamingNetworkAttestation> AttestHead(ImmutableArray<RoamingNetworkCommitSigner>  Signers,
                                                                    DateTimeOffset                              At)
        {

            var commit  = head.Commit;
            var eTags   = commit.ETags.Where(eTag => eTag.Format == ETagFormat.EffectiveTree).ToArray();

            var made    = new List<RoamingNetworkAttestation>();

            // Only with the signature algorithms of the epoch.
            foreach (var signer in Signers.Where(signer => epoch.Profiles.AllowsSignatureAlgorithm(signer.Algorithm.Name) &&
                                                           (!AttestOnlySignedHeads ||
                                                            commit.Signatures.Any(signature => signature.KeyId == signer.KeyId && signature.Role == signer.Role))))
                foreach (var eTag in eTags)
                {

                    var attestation = signer.Attest(RoamingNetworkId,
                                                    commit.Id,
                                                    commit.Revision,
                                                    eTag,
                                                    At,
                                                    At + AttestationValidity);

                    TakeAttestation(attestation, At);
                    made.Add(attestation);

                }

            if (made.Count > 0)
                selfAttestedCommit = commit.Id;

            return made;

        }

        #endregion

        #region (private) AttestNewHead()

        /// <summary>
        /// Attest the head, which just changed, with the AttestationSigners, while the history is locked, where they attest
        /// it by themselves (AttestationSigners). Failing to attest never fails a commit.
        /// </summary>
        private void AttestNewHead()
        {

            var signers = AttestationSigners;

            if (signers.IsDefaultOrEmpty)
                return;

            try
            {

                var now = Timestamp.Now;

                if (MayAttestHeadByThemselves(now))
                    AttestHead(signers, now);

            }
            catch
            { }

        }

        #endregion

        #region (private) MayAttestHeadByThemselves(At)

        /// <summary>
        /// Whether the AttestationSigners attest the head by themselves, while the history is locked: where it follows the
        /// commit they attested here last, or the RNO quorum ranks it above that commit. A head that switched to a
        /// conflicting branch by its revision alone, e.g. one pushed by another server, would be quorum-backed by their
        /// attestations and keep the head for good; it waits for a deliberate attestation (TryAttest). Where nothing was
        /// attested here yet, or that commit is no longer held, a head that another tip equals in its quorum rank waits
        /// as well.
        /// </summary>
        private Boolean MayAttestHeadByThemselves(DateTimeOffset At)
        {

            var headId = head.Commit.Id;

            if (selfAttestedCommit is RoamingNetworkCommit_Id attested && commitIndex.ContainsKey(attested))
                return IsOrFollows(headId, attested) ||
                       CompareQuorumRank(QuorumAnchoredRevisionOf(headId, At), QuorumAnchoredRevisionOf(attested, At)) > 0;

            if (tips.Count <= 1)
                return true;

            var headRank = QuorumAnchoredRevisionOf(headId, At);

            return tips.All(tip => tip == headId ||
                                   CompareQuorumRank(headRank, QuorumAnchoredRevisionOf(tip, At)) > 0);

        }

        #endregion

        #region (private) TakeAttestation(Attestation)

        /// <summary>
        /// Take the given attestation, while the history is locked: keep it, drop those no longer valid and those of commits
        /// no longer held, and announce it.
        /// </summary>
        private void TakeAttestation(RoamingNetworkAttestation  Attestation,
                                     DateTimeOffset?            At   = null)
        {

            var now = At ?? Timestamp.Now;

            attestations.RemoveAll(taken => now > taken.ValidUntil || !commitIndex.ContainsKey(taken.CommitId));
            attestations.Add(Attestation);

            // Beyond the bound, the oldest one of the key holding the most goes: a trusted attester signing many evicts its
            // own attestations, not those of the others (POI3-ISSUES.md S29).
            while (attestations.Count > MaxAttestations)
            {
                var most = attestations.GroupBy(taken => taken.KeyId).MaxBy(group => group.Count())!.Key;
                attestations.RemoveAt(attestations.FindIndex(taken => taken.KeyId == most));
            }

            PublishAttestations();

            if (!loading && tips.Count > 1 && Attestation.CommitId != head.Commit.Id)
                ReevaluateHeadLocked(now);

            // One failing subscriber must neither fail the attestation nor keep it from the others.
            foreach (var subscriber in OnAttestation?.GetInvocationList().Cast<OnRoamingNetworkAttestationDelegate>() ?? [])
            {
                try
                {
                    subscriber(Attestation);
                }
                catch
                { }
            }

        }

        #endregion

        #region (private) AttestationsOf(CommitId, At)

        /// <summary>
        /// The attestations of the given commit valid at the given time, now by default.
        /// </summary>
        private IReadOnlyList<RoamingNetworkAttestation> AttestationsOf(RoamingNetworkCommit_Id  CommitId,
                                                                        DateTimeOffset?          At)
        {

            var at = At ?? Timestamp.Now;

            return [ .. View.Attestations.Where(attestation => attestation.CommitId == CommitId && attestation.IsValidAt(at)) ];

        }

        #endregion

        #region (private) AttestedHead(At)

        /// <summary>
        /// The head and its attestations valid at the given time, without the lock. A head is shown right before it is
        /// attested here (Take): a reader coming in between, while the AttestationSigners sign it, takes the head attested
        /// last, as a reader coming a moment earlier would have. It does not wait for the lock, which the commit holds on,
        /// merging the tips, and other commits take next.
        /// </summary>
        private (RoamingNetworkHead Head, IReadOnlyList<RoamingNetworkAttestation> Attestations) AttestedHead(DateTimeOffset? At)
        {

            var head          = Head;
            var attestations  = AttestationsOf(head.Commit.Id, At);

            if (attestations.Count == 0 && !AttestationSigners.IsDefaultOrEmpty)
            {
                head          = Volatile.Read(ref attestedHead);
                attestations  = AttestationsOf(head.Commit.Id, At);
            }

            return (head, attestations);

        }

        #endregion

        #region (private) TryGetEffectiveTree(RoamingNetwork, HashAlgorithm, out Tree, out ErrorResponse)

        /// <summary>
        /// The tree of the given version with the given hash algorithm, one of the tree hash algorithms of the version, its
        /// first one by default: kept for the head, calculated again when the head changed.
        /// </summary>
        private Boolean TryGetEffectiveTree(RoamingNetwork                                         RoamingNetwork,
                                            ETagHashAlgorithm?                                     HashAlgorithm,
                                            [NotNullWhen(true)]  out RoamingNetworkEffectiveTree?  Tree,
                                            [NotNullWhen(false)] out String?                       ErrorResponse)
        {

            Tree = null;

            var hashAlgorithm = HashAlgorithm ?? RoamingNetwork.TreeHashAlgorithms[0];

            if (!RoamingNetwork.TreeHashAlgorithms.Contains(hashAlgorithm))
            {
                ErrorResponse = $"The roaming network '{RoamingNetwork.Id}' has no tree of {hashAlgorithm.ToText()}, but of {String.Join(", ", RoamingNetwork.TreeHashAlgorithms.Select(algorithm => algorithm.ToText()))}!";
                return false;
            }

            lock (treeLock)
            {

                if (!effectiveTrees.TryGetValue(hashAlgorithm, out Tree) || !ReferenceEquals(Tree.RoamingNetwork, RoamingNetwork))
                {

                    try
                    {
                        Tree = RoamingNetwork.EffectiveTree(hashAlgorithm);
                    }
                    catch (Exception e)
                    {
                        ErrorResponse = e.Message;
                        return false;
                    }

                    effectiveTrees[hashAlgorithm] = Tree;

                }

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

    }

}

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

using Newtonsoft.Json.Linq;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What a verifier requires of the checkpoints of a trusted archive segment (WWCP_POI.TS
    /// Omit&lt;HistoricalMeterPolicy, 'requirePublication'&gt;).
    /// </summary>
    /// <param name="Witnesses">The witnesses it trusts, if any.</param>
    /// <param name="RequiredWitnesses">How many of them must have signed each checkpoint.</param>
    /// <param name="Revocations">The keys compromised, as the verifier was told.</param>
    public sealed record TrustedArchivePolicy(IReadOnlyList<TrustedWitness>?  Witnesses          = null,
                                              UInt32                          RequiredWitnesses  = 0,
                                              IReadOnlyList<KeyRevocation>?   Revocations        = null)
    {

        /// <summary>
        /// The historical policy each checkpoint is verified with: no publication required.
        /// </summary>
        public HistoricalPolicy AsHistoricalPolicy()
            => new (Witnesses, RequiredWitnesses, false, Revocations);

        /// <summary>
        /// Try to read the given JSON of a policy: { "witnesses"?: [ { "witness", "key" } ], "requiredWitnesses"?,
        /// "revocations"?: [ { "keyId", "invalidFrom" } ] }.
        /// </summary>
        /// <param name="JSON">The JSON of the policy.</param>
        /// <param name="Policy">The policy.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JToken?                                          JSON,
                                       [NotNullWhen(true)]  out TrustedArchivePolicy?  Policy,
                                       [NotNullWhen(false)] out String?                ErrorResponse)
        {

            Policy         = null;
            ErrorResponse  = "Invalid trusted archive policy!";

            if (JSON is not JObject json)
                return false;

            IReadOnlyList<TrustedWitness>? witnesses = null;

            if (json["witnesses"] is JToken witnessesJSON &&
                !TrustedWitness.TryParseAll(witnessesJSON, out witnesses, out ErrorResponse))
            {
                return false;
            }

            var requiredWitnesses = 0U;

            if (json["requiredWitnesses"] is JToken requiredWitnessesJSON)
            {
                if (requiredWitnessesJSON.Type != JTokenType.Integer ||
                    requiredWitnessesJSON.Value<Int64>() is < 0 or > UInt32.MaxValue)
                {
                    ErrorResponse = "Invalid trusted archive policy!";
                    return false;
                }
                requiredWitnesses = (UInt32) requiredWitnessesJSON.Value<Int64>();
            }

            List<KeyRevocation>? revocations = null;

            if (json["revocations"] is JToken revocationsJSON)
            {

                if (revocationsJSON is not JArray revocationsArray)
                {
                    ErrorResponse = "Invalid trusted archive policy!";
                    return false;
                }

                revocations = [];

                foreach (var revocation in revocationsArray)
                {
                    if (revocation is not JObject revocationJSON                                                   ||
                        revocationJSON["keyId"]?.Type != JTokenType.String                                         ||
                        !CheckpointEvidenceRecord.TryParseIsoTimestamp(revocationJSON["invalidFrom"], out var invalidFrom))
                    {
                        ErrorResponse = "Invalid trusted archive policy!";
                        return false;
                    }
                    revocations.Add(new KeyRevocation(revocationJSON["keyId"]!.Value<String>()!, invalidFrom));
                }

            }

            Policy         = new TrustedArchivePolicy(witnesses, requiredWitnesses, revocations);
            ErrorResponse  = null;
            return true;

        }

    }


    /// <summary>
    /// A checkpoint of a trusted archive segment, by the holders and witnesses its signatures were counted for.
    /// </summary>
    /// <param name="CheckpointId">The @id of the checkpoint.</param>
    /// <param name="SignedBy">The holders of the roaming network operator that signed it.</param>
    /// <param name="WitnessedBy">The trusted witnesses that signed it.</param>
    public sealed record ArchiveCheckpointAuthority(String                  CheckpointId,
                                                    ImmutableArray<String>  SignedBy,
                                                    ImmutableArray<String>  WitnessedBy)
    {

        /// <summary>
        /// Return the JSON representation of this authority.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("checkpointId",  CheckpointId),
                    new JProperty("signedBy",      new JArray(SignedBy)),
                    new JProperty("witnessedBy",   new JArray(WitnessedBy)));

    }


    /// <summary>
    /// A trusted archive segment (WWCP_POI.TS TrustedArchiveSegment): verified, its base, every commit and every archived
    /// statement batch covered by an authenticated checkpoint line.
    /// </summary>
    /// <param name="Segment">The verified segment.</param>
    /// <param name="Coverage">What the checkpoints prove.</param>
    /// <param name="Authorities">Every checkpoint given, in the order of their sequence, by who signed it. A checkpoint
    /// whose head is the base of a later segment stands here but not among the verified checkpoint @ids: its signed head
    /// authenticates the base, but the commits Merkle tree of the commits before it is not rebuilt.</param>
    public sealed record VerifiedTrustedArchiveSegment(VerifiedArchiveSegment                      Segment,
                                                       ArchiveSegmentCoverage                      Coverage,
                                                       ImmutableArray<ArchiveCheckpointAuthority>  Authorities)
    {

        /// <summary>
        /// Return the JSON representation of this trusted segment, as WWCP_POI.TS gives it.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("priceCoverage",                  Coverage.PriceCoverage. ToJSON()),
                    new JProperty("statusCoverage",                 Coverage.StatusCoverage.ToJSON()),
                    new JProperty("uncoveredCommitIds",             new JArray(Coverage.UncoveredCommitIds)),
                    new JProperty("segmentNumber",                  Segment.Number),
                    new JProperty("rootCommitId",                   Segment.RootId),
                    new JProperty("endCommitId",                    Segment.EndId),
                    new JProperty("fromRevision",                   Segment.FromRevision),
                    new JProperty("toRevision",                     Segment.ToRevision),
                    new JProperty("baseRedacted",                   Segment.BaseRedacted),
                    new JProperty("redactedCommitIds",              new JArray(Segment.RedactedCommitIds)),
                    new JProperty("verifiedCheckpointIds",          new JArray(Segment.VerifiedCheckpointIds)),
                    new JProperty("archivedPriceCheckpointCount",   Segment.ArchivedPriceCheckpointCount),
                    new JProperty("archivedStatusCheckpointCount",  Segment.ArchivedStatusCheckpointCount),
                    new JProperty("authorities",                    new JArray(Authorities.Select(authority => authority.ToJSON()))));

    }


    /// <summary>
    /// The verification of an archive segment against authenticated checkpoints (SPECIFICATION.md 10.6; WWCP_POI.TS
    /// verifyTrustedArchiveSegment): each checkpoint authorized under the local authority, the checkpoints a line, each
    /// of the epoch of the segment with its head in the segment, and together covering the base, every commit and every
    /// archived statement batch. A later segment may begin with the signed head of the segment before.
    /// </summary>
    public static class TrustedArchiveSegment
    {

        #region Words

        /// <summary>No checkpoints given.</summary>
        public const String CheckpointsRequired  = "A trusted archive requires authenticated checkpoints!";

        /// <summary>A commit, or the base, no authenticated checkpoint proves.</summary>
        public const String CommitsNotCovered    = "The authenticated checkpoint line does not cover every archive commit!";

        /// <summary>A batch of archived statements of a checkpoint not given.</summary>
        public const String BatchNotCovered      = "An archived statement batch lacks an authenticated checkpoint!";

        #endregion

        #region TryVerify(Current, Segment, Evidence, Policy, out Verified, out ErrorResponse)

        /// <summary>
        /// Verify the given archive segment against the given checkpoints, each with the roaming network operator of its
        /// time, under the given local authorization and as the given policy requires.
        /// </summary>
        /// <param name="Current">The current local authorization: a trust context or a historical trust context.</param>
        /// <param name="Segment">The JSON of the archive segment.</param>
        /// <param name="Evidence">The checkpoints, with the operator of their time.</param>
        /// <param name="Policy">What the verifier requires of each checkpoint.</param>
        /// <param name="Verified">The trusted segment.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryVerify(IRoamingNetworkTrustAuthority                             Current,
                                        JObject                                                   Segment,
                                        IReadOnlyList<ArchiveCheckpointEvidence>                  Evidence,
                                        TrustedArchivePolicy?                                     Policy,
                                        [NotNullWhen(true)]  out VerifiedTrustedArchiveSegment?  Verified,
                                        [NotNullWhen(false)] out String?                          ErrorResponse)
        {

            Verified = null;

            if (Current is null)
            {
                ErrorResponse = "Local authority required!";
                return false;
            }

            if (!HistoricalTrustContext.IsActive(Current, out ErrorResponse))
                return false;

            if (Evidence is null || Evidence.Count == 0)
            {
                ErrorResponse = CheckpointsRequired;
                return false;
            }

            var policy   = (Policy ?? new TrustedArchivePolicy()).AsHistoricalPolicy();
            var checkedC = new List<AuthorizedCheckpoint>(Evidence.Count);

            foreach (var entry in Evidence)
            {

                if (entry?.Checkpoint is not JObject checkpointJSON)
                {
                    ErrorResponse = "The checkpoint must be a JSON object!";
                    return false;
                }

                if (!RoamingNetworkCheckpoint.TryParse(checkpointJSON, out var checkpoint, out ErrorResponse) ||
                    !AuthorizedCheckpoint.TryVerify(Current, checkpoint, entry.Operator, policy, out var authorized, out ErrorResponse))
                {
                    return false;
                }

                checkedC.Add(authorized);

            }

            var ordered      = checkedC.OrderBy(authorized => authorized.Checkpoint.Sequence).ToArray();
            var checkpoints  = ordered.Select(authorized => authorized.Checkpoint).ToArray();

            if (!SessionPriceEvidence.TryVerifyCheckpointLine(checkpoints, out ErrorResponse))
                return false;

            if (Segment is null)
            {
                ErrorResponse = "An archive segment must be a JSON object!";
                return false;
            }

            if (!ArchiveSegmentRedactor.TryCheck(Segment, checkpoints, true, out var segment, out var coverage, out ErrorResponse))
                return false;

            if (coverage!.UncoveredCommitIds.Length > 0)
            {
                ErrorResponse = CommitsNotCovered;
                return false;
            }

            if (coverage.PriceCoverage. MissingCheckpointIds.Length > 0 ||
                coverage.StatusCoverage.MissingCheckpointIds.Length > 0)
            {
                ErrorResponse = BatchNotCovered;
                return false;
            }

            if (!HistoricalTrustContext.IsActive(Current, out ErrorResponse))
                return false;

            Verified       = new VerifiedTrustedArchiveSegment(segment,
                                                               coverage,
                                                               [.. ordered.Select(authorized => new ArchiveCheckpointAuthority(authorized.Checkpoint.Id.ToString(),
                                                                                                                               authorized.SignedBy,
                                                                                                                               authorized.WitnessedBy))]);
            ErrorResponse  = null;
            return true;

        }

        #endregion

    }

}

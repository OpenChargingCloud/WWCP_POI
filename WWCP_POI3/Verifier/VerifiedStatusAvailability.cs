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
    /// Policy options for windowed AFIR / SLA operational availability verification (SPECIFICATION.md, section 14.11;
    /// WWCP_POI.TS StatusAvailabilityPolicy).
    /// </summary>
    public sealed record StatusAvailabilityPolicy(Int32?                          MinimumAvailabilityBasisPoints   = null,
                                                  Boolean                         RequireCompleteCoverage          = false,
                                                  Boolean                         RequireCheckpoints               = false,
                                                  IReadOnlyList<TrustedWitness>?  Witnesses                        = null,
                                                  Int32                           RequiredWitnesses                = 0,
                                                  IReadOnlyList<KeyRevocation>?   Revocations                      = null)
    {

        /// <summary>
        /// Whether the key of the given @id is compromised at the given time.
        /// </summary>
        public Boolean IsRevoked(String          KeyId,
                                 DateTimeOffset  At)
            => Revocations?.Any(revocation => revocation.KeyId == KeyId && At >= revocation.InvalidFrom) == true;

    }


    /// <summary>
    /// One contiguous half-open interval [From, Until) in a verified operational availability timeline
    /// (SPECIFICATION.md, section 14.11).
    /// </summary>
    /// <param name="From">Start of the segment (inclusive).</param>
    /// <param name="Until">End of the segment (exclusive).</param>
    /// <param name="DurationMs">Exact integer millisecond duration (Until - From).</param>
    /// <param name="Classification">"up", "down", or "unknown".</param>
    /// <param name="Status">Operational status of the covering statement, or null when "unknown".</param>
    /// <param name="AdminStatus">Administrative status of the covering statement, if any.</param>
    /// <param name="StatementDigest">Digest of the covering statement, or null when "unknown".</param>
    public sealed record StatusTimelineSegment(DateTimeOffset  From,
                                               DateTimeOffset  Until,
                                               Int64           DurationMs,
                                               String          Classification,
                                               String?         Status,
                                               String?         AdminStatus,
                                               String?         StatementDigest);


    /// <summary>
    /// Deterministic windowed availability / AFIR uptime audit result over CPO-signed operational status statements
    /// (SPECIFICATION.md, section 14.11; WWCP_POI.TS VerifiedStatusAvailability).
    /// </summary>
    public sealed record VerifiedStatusAvailability(VerifiedChargingStation                Station,
                                                    String                                 EntityType,
                                                    String                                 EntityId,
                                                    DateTimeOffset                         WindowStart,
                                                    DateTimeOffset                         WindowEnd,
                                                    Int64                                  TotalMs,
                                                    Int64                                  UpMs,
                                                    Int64                                  DownMs,
                                                    Int64                                  UnknownMs,
                                                    Int32                                  AvailabilityBasisPoints,
                                                    Boolean                                MeetsTarget,
                                                    ImmutableArray<StatusTimelineSegment>  Timeline,
                                                    ImmutableArray<String>                 CheckpointIds,
                                                    ImmutableArray<String>                 WitnessedBy)
    {

        #region (static) TryVerify(Station, EntityType, EntityId, WindowStart, WindowEnd, Statements, out Availability, out ErrorResponse, Checkpoints = null, Proofs = null, Policy = null)

        /// <summary>
        /// Verify a contiguous chain of CPO-signed operational status statements for <paramref name="EntityType"/> /
        /// <paramref name="EntityId"/> over the half-open window [<paramref name="WindowStart"/>, <paramref name="WindowEnd"/>)
        /// against <paramref name="Station"/> and optional witnessed checkpoints (SPECIFICATION.md, section 14.11).
        /// </summary>
        public static Boolean TryVerify(VerifiedChargingStation                             Station,
                                        String                                              EntityType,
                                        String                                              EntityId,
                                        DateTimeOffset                                      WindowStart,
                                        DateTimeOffset                                      WindowEnd,
                                        IEnumerable<RoamingNetworkStatusStatement>          Statements,
                                        [NotNullWhen(true)]  out VerifiedStatusAvailability? Availability,
                                        [NotNullWhen(false)] out String?                    ErrorResponse,
                                        IEnumerable<RoamingNetworkCheckpoint>?              Checkpoints   = null,
                                        IEnumerable<RoamingNetworkStatusStatementProof>?    Proofs        = null,
                                        StatusAvailabilityPolicy?                           Policy        = null)
        {

            Availability = null;

            if (Station is null)
            {
                ErrorResponse = "A verified charging station is required!";
                return false;
            }

            var policy = Policy ?? new StatusAvailabilityPolicy();

            if (policy.MinimumAvailabilityBasisPoints is Int32 minBps && (minBps < 0 || minBps > 10_000))
            {
                ErrorResponse = "minimumAvailabilityBasisPoints must be between 0 and 10000!";
                return false;
            }

            if (policy.RequiredWitnesses < 0)
            {
                ErrorResponse = "requiredWitnesses must not be negative!";
                return false;
            }

            var wStartMs = WindowStart.ToUnixTimeMilliseconds();
            var wEndMs   = WindowEnd.  ToUnixTimeMilliseconds();

            if (wEndMs <= wStartMs)
            {
                ErrorResponse = "The availability audit windowEnd must be strictly after windowStart!";
                return false;
            }

            if (!RoamingNetworkStatusStatement.IsEntityType(EntityType))
            {
                ErrorResponse = $"Invalid entityType '{EntityType}' for availability verification!";
                return false;
            }

            var operatorId = VerifiedChargingStation.IdOf(Station.Operator);
            var expectedId = EntityType switch {
                                 nameof(ChargingPool)    => VerifiedChargingStation.IdOf(Station.ChargingPool),
                                 nameof(ChargingStation) => VerifiedChargingStation.IdOf(Station.ChargingStation),
                                 _                       => Station.EVSEs.Select(evse => VerifiedChargingStation.IdOf(evse)).FirstOrDefault(id => id == EntityId) ?? ""
                             };

            if (String.IsNullOrEmpty(expectedId) || expectedId != EntityId)
            {
                ErrorResponse = $"The {EntityType} '{EntityId}' is not given in exact spelling by the verified charging station proof!";
                return false;
            }

            if (Statements is null)
            {
                ErrorResponse = "At least one status statement is required for availability verification!";
                return false;
            }

            // Deduplicate exact digests while detecting split views and preserving chain validation.
            var byDigest   = new Dictionary<String, RoamingNetworkStatusStatement>(StringComparer.Ordinal);
            var signedWith = new Dictionary<String, POIPublicKey>(StringComparer.Ordinal);

            foreach (var statement in Statements)
            {

                if (statement is null)
                {
                    ErrorResponse = "Status statements must not contain null entries!";
                    return false;
                }

                if (statement.RoamingNetworkId != Station.RoamingNetworkId)
                {
                    ErrorResponse = $"The status statement {statement.Digest} belongs to roaming network '{statement.RoamingNetworkId}', not '{Station.RoamingNetworkId}'!";
                    return false;
                }

                if (statement.EntityType != EntityType || statement.EntityId != EntityId)
                {
                    ErrorResponse = $"The status statement {statement.Digest} targets {statement.EntityType} '{statement.EntityId}', not {EntityType} '{EntityId}'!";
                    return false;
                }

                if (statement.Signer.ToString() != operatorId)
                {
                    ErrorResponse = $"The status statement {statement.Digest} is not signed by '{operatorId}'!";
                    return false;
                }

                if (policy.IsRevoked(statement.KeyId, statement.SignedAt))
                {
                    ErrorResponse = $"The signing key '{statement.KeyId}' of status statement {statement.Digest} was revoked at {statement.SignedAt:O}!";
                    return false;
                }

                if (!statement.TryVerify(Station.OperatorSigningKeys, out ErrorResponse))
                    return false;

                signedWith[statement.Digest] = Station.OperatorSigningKeys.First(key => key.Id == statement.KeyId);
                byDigest.TryAdd(statement.Digest, statement);

            }

            if (byDigest.Count == 0)
            {
                ErrorResponse = "At least one status statement is required for availability verification!";
                return false;
            }

            var ordered = byDigest.Values.OrderBy(statement => statement.Sequence).ToArray();

            if (ordered.Select(statement => statement.Sequence).Distinct().Count() != ordered.Length)
            {
                ErrorResponse = $"Split view detected: multiple distinct status statements share one sequence for {EntityType} '{EntityId}'!";
                return false;
            }

            for (var i = 1; i < ordered.Length; i++)
            {
                if (!ordered[i].Follows(ordered[i - 1]))
                {
                    ErrorResponse = $"Status statement chain gap or digest mismatch between sequence {ordered[i - 1].Sequence} and {ordered[i].Sequence}!";
                    return false;
                }

                if (ordered[i].ValidFrom < ordered[i - 1].ValidFrom)
                {
                    ErrorResponse = $"Status statement {ordered[i].Sequence} has validFrom before statement {ordered[i - 1].Sequence}!";
                    return false;
                }
            }

            // Optional checkpoint & witness inclusion verification.
            var checkpointList      = (Checkpoints ?? []).ToArray();
            var proofList           = (Proofs      ?? []).ToArray();
            var checkpointsById     = new Dictionary<RoamingNetworkCheckpoint_Id, RoamingNetworkCheckpoint>();
            var checkpointWitnesses = new Dictionary<RoamingNetworkCheckpoint_Id, ImmutableHashSet<String>>();

            if (checkpointList.Length > 0 || proofList.Length > 0 || policy.RequireCheckpoints || policy.RequiredWitnesses > 0)
            {

                foreach (var checkpoint in checkpointList)
                {

                    if (checkpoint is null)
                    {
                        ErrorResponse = "Checkpoints must not contain null entries!";
                        return false;
                    }

                    if (!TryVerifyCheckpoint(Station, checkpoint, policy, out var witnessedBy, out ErrorResponse))
                        return false;

                    checkpointsById[checkpoint.Id]     = checkpoint;
                    checkpointWitnesses[checkpoint.Id] = witnessedBy;

                }

            }

            var provenDigests     = new HashSet<String>(StringComparer.Ordinal);
            var usedCheckpointIds = new HashSet<String>(StringComparer.Ordinal);
            var usedWitnesses     = new HashSet<String>(StringComparer.Ordinal);

            foreach (var proof in proofList)
            {

                if (proof is null)
                {
                    ErrorResponse = "Status statement proofs must not contain null entries!";
                    return false;
                }

                if (!byDigest.ContainsKey(proof.StatusStatement.Digest))
                {
                    ErrorResponse = $"Status statement proof references statement '{proof.StatusStatement.Digest}', which is not part of the audited chain!";
                    return false;
                }

                if (!checkpointsById.TryGetValue(proof.CheckpointId, out var checkpoint))
                {
                    ErrorResponse = $"Status statement proof references checkpoint '{proof.CheckpointId}', which was not supplied!";
                    return false;
                }

                if (!proof.Verify(checkpoint, out ErrorResponse))
                    return false;

                if (proof.StatusStatement.SignedAt > checkpoint.CreatedAt)
                {
                    ErrorResponse = $"Status statement '{proof.StatusStatement.Digest}' was signed after checkpoint '{checkpoint.Id}' was created!";
                    return false;
                }

                provenDigests.    Add(proof.StatusStatement.Digest);
                usedCheckpointIds.Add(checkpoint.Id.ToString());

                if (checkpointWitnesses.TryGetValue(checkpoint.Id, out var witnesses))
                    foreach (var witness in witnesses)
                        usedWitnesses.Add(witness);

            }

            if ((policy.RequireCheckpoints || policy.RequiredWitnesses > 0) &&
                ordered.FirstOrDefault(statement => !provenDigests.Contains(statement.Digest)) is RoamingNetworkStatusStatement unproven)
            {
                ErrorResponse = $"Status statement {unproven.Sequence} ('{unproven.Digest}') has no verified checkpoint inclusion proof!";
                return false;
            }

            // Deterministic integer-millisecond interval coverage over [wStartMs, wEndMs).
            var totalMs   = wEndMs - wStartMs;
            var upMs      = 0L;
            var downMs    = 0L;
            var unknownMs = 0L;
            var cursorMs  = wStartMs;
            var timeline  = new List<StatusTimelineSegment>();

            for (var i = 0; i < ordered.Length; i++)
            {

                var s        = ordered[i];
                var key      = signedWith[s.Digest];
                var sStartMs = s.ValidFrom.ToUnixTimeMilliseconds();

                var effEndMs = Int64.MaxValue;

                if (i + 1 < ordered.Length)
                    effEndMs = Math.Min(effEndMs, ordered[i + 1].ValidFrom.ToUnixTimeMilliseconds());

                if (s.ValidUntil.HasValue)
                    effEndMs = Math.Min(effEndMs, s.ValidUntil.Value.ToUnixTimeMilliseconds());

                if (key.NotAfter.HasValue)
                    effEndMs = Math.Min(effEndMs, key.NotAfter.Value.ToUnixTimeMilliseconds());

                if (effEndMs < sStartMs)
                    effEndMs = sStartMs;

                var segStartMs = Math.Max(wStartMs, sStartMs);
                var segEndMs   = Math.Min(wEndMs,   effEndMs);

                if (segEndMs <= segStartMs)
                    continue;

                if (segStartMs > cursorMs)
                {
                    var gapMs  = segStartMs - cursorMs;
                    unknownMs += gapMs;
                    timeline.Add(new StatusTimelineSegment(DateTimeOffset.FromUnixTimeMilliseconds(cursorMs),
                                                           DateTimeOffset.FromUnixTimeMilliseconds(segStartMs),
                                                           gapMs,
                                                           "unknown",
                                                           null,
                                                           null,
                                                           null));
                }

                var durMs          = segEndMs - segStartMs;
                var classification = s.IsUsable ? "up" : "down";

                if (s.IsUsable)
                    upMs   += durMs;
                else
                    downMs += durMs;

                timeline.Add(new StatusTimelineSegment(DateTimeOffset.FromUnixTimeMilliseconds(segStartMs),
                                                       DateTimeOffset.FromUnixTimeMilliseconds(segEndMs),
                                                       durMs,
                                                       classification,
                                                       s.Status,
                                                       s.AdminStatus,
                                                       s.Digest));

                cursorMs = segEndMs;

            }

            if (cursorMs < wEndMs)
            {
                var gapMs  = wEndMs - cursorMs;
                unknownMs += gapMs;
                timeline.Add(new StatusTimelineSegment(DateTimeOffset.FromUnixTimeMilliseconds(cursorMs),
                                                       DateTimeOffset.FromUnixTimeMilliseconds(wEndMs),
                                                       gapMs,
                                                       "unknown",
                                                       null,
                                                       null,
                                                       null));
            }

            var availabilityBps = (Int32) (((Int128) upMs * 10_000) / totalMs);
            var targetBps       = policy.MinimumAvailabilityBasisPoints ?? 0;
            var coverageOk      = !policy.RequireCompleteCoverage || unknownMs == 0;
            var uptimeOk        = (Int128) upMs * 10_000 >= (Int128) targetBps * totalMs;

            Availability = new VerifiedStatusAvailability(Station,
                                                          EntityType,
                                                          EntityId,
                                                          DateTimeOffset.FromUnixTimeMilliseconds(wStartMs),
                                                          DateTimeOffset.FromUnixTimeMilliseconds(wEndMs),
                                                          totalMs,
                                                          upMs,
                                                          downMs,
                                                          unknownMs,
                                                          availabilityBps,
                                                          coverageOk && uptimeOk,
                                                          [ .. timeline ],
                                                          [ .. usedCheckpointIds.Order(StringComparer.Ordinal) ],
                                                          [ .. usedWitnesses.    Order(StringComparer.Ordinal) ]);

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) TryVerifyCheckpoint(Station, Checkpoint, Policy, out WitnessedBy, out ErrorResponse)

        private static Boolean TryVerifyCheckpoint(VerifiedChargingStation                      Station,
                                                   RoamingNetworkCheckpoint                     Checkpoint,
                                                   StatusAvailabilityPolicy                     Policy,
                                                   out ImmutableHashSet<String>                 WitnessedBy,
                                                   [NotNullWhen(false)] out String?             ErrorResponse)
        {

            WitnessedBy   = [];
            ErrorResponse = null;

            if (Checkpoint.RoamingNetworkId != Station.RoamingNetworkId)
            {
                ErrorResponse = $"Checkpoint '{Checkpoint.Id}' belongs to roaming network '{Checkpoint.RoamingNetworkId}', not '{Station.RoamingNetworkId}'!";
                return false;
            }

            if (Station.Proof.RoamingNetwork[RoamingNetwork.PropertyKeys.Operator] is not JObject operatorJSON ||
                !RoamingNetworkOperator.TryParse(operatorJSON, out var rno, out ErrorResponse))
            {
                ErrorResponse ??= "The station proof carries no valid roaming network operator!";
                return false;
            }

            if (rno.KeyStatement is not RoamingNetworkKeyStatement keyStatement)
            {
                ErrorResponse = "The roaming network operator in the station proof states no keys!";
                return false;
            }

            IReadOnlyDictionary<String, String>? verifiedHolders;
            Int32 requiredConsensus;

            if (Station.VerifiedTrustContext is RoamingNetworkTrustContext trustContext)
            {
                if (!trustContext.TryVerify(keyStatement, rno.IdentityKeys, out verifiedHolders, out ErrorResponse, Station.Verification.VerifiedAt))
                    return false;

                requiredConsensus = trustContext.RequiredConsensus;
            }
            else if (Station.AuthorizedTrustAnchor is RoamingNetworkTrustAnchor trustAnchor)
            {
                if (!keyStatement.TryVerify(trustAnchor.Holders, rno.IdentityKeys, out verifiedHolders, out ErrorResponse, trustAnchor.MinConsensus, Station.Verification.VerifiedAt))
                    return false;

                requiredConsensus = Math.Max(trustAnchor.MinConsensus, keyStatement.MinConsensus);
            }
            else
            {
                ErrorResponse = "The verified station has no trust anchor or trust context for checkpoint verification!";
                return false;
            }

            var holderOf     = verifiedHolders!;

            var identityPool = keyStatement.IdentityKeys.Concat(rno.IdentityKeys).ToArray();
            var trustedIds   = holderOf.Keys.ToHashSet(StringComparer.Ordinal);
            var signedBy     = new HashSet<String>(StringComparer.Ordinal);
            var witnessedBy  = new HashSet<String>(StringComparer.Ordinal);
            var witnessKeys  = new HashSet<String>(StringComparer.Ordinal);

            foreach (var signature in Checkpoint.Signatures)
            {

                if (signature.SignedAt < Checkpoint.CreatedAt ||
                    Policy.IsRevoked(signature.KeyId, signature.SignedAt))
                {
                    continue;
                }

                if (signature.Role == RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                {

                    foreach (var certificate in rno.SigningKeyCertificates)
                    {
                        if (certificate.SigningKey.Id                       == signature.KeyId &&
                            certificate.RoamingNetworkOperatorId            == rno.Id          &&
                            certificate.SigningKey.IsValidAt(signature.SignedAt)               &&
                            certificate.SigningKey.MaySign(POIKeyUsages.Party)                 &&
                            !Policy.IsRevoked(certificate.KeyId, signature.SignedAt)           &&
                            certificate.TryVerify(identityPool, out _, out _, trustedIds)      &&
                            holderOf.TryGetValue(certificate.KeyId, out var holder)            &&
                            Checkpoint.VerifySignature(signature, certificate.SigningKey.Key, certificate.SigningKey.Id, out _))
                        {
                            signedBy.Add(holder);
                            break;
                        }
                    }

                }
                else if (signature.Role == RoamingNetworkCommitSignatureRoles.Witness)
                {

                    if (Policy.Witnesses?.FirstOrDefault(w => w.Witness == signature.Signer && w.Key.Id == signature.KeyId) is TrustedWitness witness &&
                        witness.Key.IsValidAt(signature.SignedAt)                &&
                        witness.Key.MaySign(POIKeyUsages.Party)                  &&
                        !witnessKeys.Contains(witness.Key.Id)                    &&
                        Checkpoint.VerifySignature(signature, witness.Key.Key, witness.Key.Id, out _))
                    {
                        witnessedBy.Add(witness.Witness);
                        witnessKeys.Add(witness.Key.Id);
                    }

                }

            }

            if (signedBy.Count < requiredConsensus)
            {
                ErrorResponse = $"Checkpoint '{Checkpoint.Id}' is signed by {signedBy.Count} holder(s) of the roaming network operator, not {requiredConsensus}!";
                return false;
            }

            if (witnessedBy.Count < Policy.RequiredWitnesses)
            {
                ErrorResponse = $"Checkpoint '{Checkpoint.Id}' is signed by {witnessedBy.Count} trusted witness(es), not {Policy.RequiredWitnesses}!";
                return false;
            }

            WitnessedBy   = [ .. witnessedBy ];
            ErrorResponse = null;
            return true;

        }

        #endregion

    }

}

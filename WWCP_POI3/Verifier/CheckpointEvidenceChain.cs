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
using System.Security.Cryptography;
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    #region Policy

    /// <summary>
    /// When an algorithm may make evidence: from From on, before Until; evidence made with it is preserved by a renewal
    /// observed before RenewBefore (SPECIFICATION.md 14.13).
    /// </summary>
    /// <param name="From">The first time the algorithm may make evidence.</param>
    /// <param name="Until">The time from which on it may make no more evidence.</param>
    /// <param name="RenewBefore">The time by which evidence made with it must be renewed.</param>
    public sealed record AlgorithmLifetime(DateTimeOffset  From,
                                           DateTimeOffset  Until,
                                           DateTimeOffset  RenewBefore);

    /// <summary>
    /// When a signature algorithm may make evidence, and how long its public keys must be at least.
    /// </summary>
    /// <param name="From">The first time the algorithm may make evidence.</param>
    /// <param name="Until">The time from which on it may make no more evidence.</param>
    /// <param name="RenewBefore">The time by which evidence made with it must be renewed.</param>
    /// <param name="MinPublicKeyBytes">The least length of a public key of a signature counted.</param>
    public sealed record SignatureAlgorithmLifetime(DateTimeOffset  From,
                                                    DateTimeOffset  Until,
                                                    DateTimeOffset  RenewBefore,
                                                    Int64           MinPublicKeyBytes);


    /// <summary>
    /// The local long-term verification policy of a checkpoint evidence chain (WWCP_POI.TS EvidenceChainPolicy): the
    /// lifetimes of its hash and signature algorithms, the signature algorithms a renewal record is counted in, and the
    /// witnesses and revocations of the verifier.
    /// </summary>
    /// <param name="Version">The version of the policy, named in the result.</param>
    /// <param name="Hashes">The lifetimes of the hash algorithms ("sha256", "sha384", "sha512").</param>
    /// <param name="Signatures">The lifetimes of the signature algorithms, e.g. "Ed25519" or "ML-DSA-65".</param>
    /// <param name="RecordAlgorithms">The signature algorithms an evidence record is counted in, each one of Signatures.</param>
    /// <param name="Witnesses">The witnesses the verifier trusts.</param>
    /// <param name="RequiredWitnesses">How many trusted witnesses a checkpoint and a record need.</param>
    /// <param name="Revocations">Keys revoked from a point in time on.</param>
    public sealed record EvidenceChainPolicy(String                                                     Version,
                                             IReadOnlyDictionary<String, AlgorithmLifetime>             Hashes,
                                             IReadOnlyDictionary<String, SignatureAlgorithmLifetime>    Signatures,
                                             IReadOnlyList<String>                                      RecordAlgorithms,
                                             IReadOnlyList<TrustedWitness>?                             Witnesses           = null,
                                             Int64                                                      RequiredWitnesses   = 0,
                                             IReadOnlyList<KeyRevocation>?                              Revocations         = null)
    {

        /// <summary>
        /// The refusal of a policy that is not one.
        /// </summary>
        public const String Invalid = "Invalid long-term verification policy!";

        /// <summary>
        /// The signature algorithms a policy may name (WWCP_POI.TS SIGNATURE_ALGORITHMS).
        /// </summary>
        public static readonly ImmutableArray<String> SignatureAlgorithms = [
            "Ed25519", "Ed448", "EdDSA",
            "ES256", "ES384", "ES512", "ES256K",
            "ESP256", "ESP384", "ESP512",
            "ESB256", "ESB320", "ESB384", "ESB512",
            "ML-DSA-44", "ML-DSA-65", "ML-DSA-87"
        ];

        private static readonly Regex KeyIdPattern = new (@"^[0-9a-f]{64}\z", RegexOptions.CultureInvariant);

        #region IsValid

        /// <summary>
        /// Whether this policy is one (WWCP_POI.TS validatePolicy): a version, known algorithms of lifetimes From before
        /// Until not after RenewBefore, signature keys of at least one byte, record algorithms among the signature
        /// algorithms, no negative witness count, revocations of 64 hex @ids.
        /// </summary>
        public Boolean IsValid
        {
            get
            {

                static Boolean lifetime(DateTimeOffset From, DateTimeOffset Until, DateTimeOffset RenewBefore)
                    => From < Until && Until <= RenewBefore;

                return !String.IsNullOrWhiteSpace(Version)                                                                       &&
                       Hashes           is not null                                                                              &&
                       Signatures       is not null                                                                              &&
                       RecordAlgorithms is not null                                                                              &&
                       RequiredWitnesses >= 0                                                                                    &&
                       (Revocations?.All(revocation => revocation is not null && KeyIdPattern.IsMatch(revocation.KeyId ?? "")) ?? true) &&
                       Hashes.    All(hash      => hash.Value is not null                                    &&
                                                   ETagHashAlgorithmExtensions.TryParse(hash.Key, out _)     &&
                                                   lifetime(hash.Value.From, hash.Value.Until, hash.Value.RenewBefore))            &&
                       Signatures.All(signature => signature.Value is not null                               &&
                                                   SignatureAlgorithms.Contains(signature.Key)               &&
                                                   lifetime(signature.Value.From, signature.Value.Until, signature.Value.RenewBefore) &&
                                                   signature.Value.MinPublicKeyBytes >= 1)                                           &&
                       RecordAlgorithms.Count > 0                                                                                &&
                       RecordAlgorithms.All(algorithm => algorithm is not null && Signatures.ContainsKey(algorithm));

            }
        }

        #endregion

        #region (static) TryParse(JSON, out Policy, out ErrorResponse)

        /// <summary>
        /// Try to read the given JSON of a policy: { "version", "hashes": { name: { "from", "until", "renewBefore" } },
        /// "signatures": { name: { "from", "until", "renewBefore", "minPublicKeyBytes" } }, "recordAlgorithms",
        /// "witnesses"?, "requiredWitnesses"?, "revocations"?: [ { "keyId", "invalidFrom" } ] }. Whether it is a valid
        /// policy, verifying a chain tells.
        /// </summary>
        /// <param name="JSON">The JSON of the policy.</param>
        /// <param name="Policy">The policy.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JToken?                                         JSON,
                                       [NotNullWhen(true)]  out EvidenceChainPolicy?  Policy,
                                       [NotNullWhen(false)] out String?               ErrorResponse)
        {

            Policy         = null;
            ErrorResponse  = Invalid;

            if (JSON is not JObject json                                                   ||
                json["version"]          is not JValue { Type: JTokenType.String } version ||
                json["hashes"]           is not JObject hashesJSON                         ||
                json["signatures"]       is not JObject signaturesJSON                     ||
                json["recordAlgorithms"] is not JArray  recordAlgorithmsJSON)
            {
                return false;
            }

            static Boolean time(JObject JSON, String Name, out DateTimeOffset Time)
                => CheckpointEvidenceRecord.TryParseIsoTimestamp(JSON[Name], out Time);

            var hashes = new Dictionary<String, AlgorithmLifetime>(StringComparer.Ordinal);

            foreach (var hash in hashesJSON.Properties())
            {
                if (hash.Value is not JObject rule              ||
                    !time(rule, "from",        out var from)    ||
                    !time(rule, "until",       out var until)   ||
                    !time(rule, "renewBefore", out var renewBefore))
                {
                    return false;
                }
                hashes[hash.Name] = new AlgorithmLifetime(from, until, renewBefore);
            }

            var signatures = new Dictionary<String, SignatureAlgorithmLifetime>(StringComparer.Ordinal);

            foreach (var signature in signaturesJSON.Properties())
            {
                if (signature.Value is not JObject rule                  ||
                    !time(rule, "from",        out var from)             ||
                    !time(rule, "until",       out var until)            ||
                    !time(rule, "renewBefore", out var renewBefore)      ||
                    rule["minPublicKeyBytes"] is not JValue { Type: JTokenType.Integer } minPublicKeyBytes)
                {
                    return false;
                }
                signatures[signature.Name] = new SignatureAlgorithmLifetime(from, until, renewBefore, minPublicKeyBytes.Value<Int64>());
            }

            var recordAlgorithms = new List<String>();

            foreach (var algorithm in recordAlgorithmsJSON)
            {
                if (algorithm.Type != JTokenType.String)
                    return false;
                recordAlgorithms.Add(algorithm.Value<String>()!);
            }

            IReadOnlyList<TrustedWitness>? witnesses = null;

            if (json["witnesses"] is JToken witnessesJSON &&
                !TrustedWitness.TryParseAll(witnessesJSON, out witnesses, out ErrorResponse))
            {
                return false;
            }

            var requiredWitnesses = 0L;

            if (json["requiredWitnesses"] is JToken requiredWitnessesJSON)
            {
                if (requiredWitnessesJSON.Type != JTokenType.Integer)
                {
                    ErrorResponse = Invalid;
                    return false;
                }
                requiredWitnesses = requiredWitnessesJSON.Value<Int64>();
            }

            List<KeyRevocation>? revocations = null;

            if (json["revocations"] is JToken revocationsJSON)
            {

                if (revocationsJSON is not JArray revocationsArray)
                {
                    ErrorResponse = Invalid;
                    return false;
                }

                revocations = [];

                foreach (var revocation in revocationsArray)
                {
                    if (revocation is not JObject revocationJSON                    ||
                        revocationJSON["keyId"]?.Type != JTokenType.String          ||
                        !time(revocationJSON, "invalidFrom", out var invalidFrom))
                    {
                        ErrorResponse = Invalid;
                        return false;
                    }
                    revocations.Add(new KeyRevocation(revocationJSON["keyId"]!.Value<String>()!, invalidFrom));
                }

            }

            Policy         = new EvidenceChainPolicy(version.Value<String>()!, hashes, signatures, recordAlgorithms, witnesses, requiredWitnesses, revocations);
            ErrorResponse  = null;
            return true;

        }

        #endregion

    }

    #endregion

    #region Input

    /// <summary>
    /// An independently authenticated observation of an evidence record: when it was seen, and the SHA-512 of its full
    /// canonical JSON. Never derived from the chain it is given with.
    /// </summary>
    /// <param name="ObservedAt">When the record was observed.</param>
    /// <param name="FullRecordSHA512">The lowercase hex SHA-512 of the canonical JSON of the full record.</param>
    public sealed record EvidenceObservation(DateTimeOffset  ObservedAt,
                                             String          FullRecordSHA512);

    /// <summary>
    /// An evidence record of a chain, with the roaming network operator of its time.
    /// </summary>
    /// <param name="Record">The JSON of the checkpoint evidence record.</param>
    /// <param name="Operator">The roaming network operator of its time.</param>
    public sealed record EvidenceChainEntry(JToken?  Record,
                                            JToken?  Operator);

    /// <summary>
    /// A checkpoint, with the roaming network operator of its time, as a long-term evidence chain and a trusted archive
    /// segment take it (WWCP_POI.TS ArchiveCheckpointEvidence).
    /// </summary>
    /// <param name="Checkpoint">The JSON of the checkpoint.</param>
    /// <param name="Operator">The roaming network operator of its time.</param>
    public sealed record ArchiveCheckpointEvidence(JToken?  Checkpoint,
                                                   JToken?  Operator);

    #endregion

    #region Result

    /// <summary>
    /// What the policy decided on a verified signature: "eligible", or "EVIDENCE_ALGORITHM_INVALID",
    /// "EVIDENCE_RENEWAL_OVERDUE" or "EVIDENCE_KEY_TOO_SMALL".
    /// </summary>
    /// <param name="Algorithm">The algorithm of the signature.</param>
    /// <param name="KeyId">The @id of its key.</param>
    /// <param name="SignedAt">When it was signed.</param>
    /// <param name="PublicKeyBytes">The length of the public key it verified with.</param>
    /// <param name="Result">What the policy decided.</param>
    public sealed record EvidenceSignatureDecision(String          Algorithm,
                                                   String          KeyId,
                                                   DateTimeOffset  SignedAt,
                                                   Int32           PublicKeyBytes,
                                                   String          Result)
    {

        /// <summary>The signature counts.</summary>
        public const String Eligible          = "eligible";

        /// <summary>Its algorithm may not make evidence at that time, or it was signed after the evidence was made.</summary>
        public const String AlgorithmInvalid  = "EVIDENCE_ALGORITHM_INVALID";

        /// <summary>The evidence was not renewed before its algorithm had to be renewed.</summary>
        public const String RenewalOverdue    = "EVIDENCE_RENEWAL_OVERDUE";

        /// <summary>Its public key is shorter than the policy requires.</summary>
        public const String KeyTooSmall       = "EVIDENCE_KEY_TOO_SMALL";

        /// <summary>
        /// Return the JSON representation of this decision.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("algorithm",       Algorithm),
                    new JProperty("keyId",           KeyId),
                    new JProperty("signedAt",        SignedAt.ToISO8601()),
                    new JProperty("publicKeyBytes",  PublicKeyBytes),
                    new JProperty("result",          Result));

    }

    /// <summary>
    /// A checkpoint of a verified evidence chain: its hash algorithm, until when it is protected, who signed it, and the
    /// decisions on its signatures.
    /// </summary>
    public sealed record EvidenceCheckpointDecision(String                                      CheckpointId,
                                                    String                                      HashAlgorithm,
                                                    DateTimeOffset                              ProtectedThrough,
                                                    ImmutableArray<String>                      Holders,
                                                    ImmutableArray<String>                      Witnesses,
                                                    ImmutableArray<EvidenceSignatureDecision>   Signatures)
    {

        /// <summary>
        /// Return the JSON representation of this checkpoint decision.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("checkpointId",      CheckpointId),
                    new JProperty("hashAlgorithm",     HashAlgorithm),
                    new JProperty("protectedThrough",  ProtectedThrough.ToISO8601()),
                    new JProperty("holders",           new JArray(Holders)),
                    new JProperty("witnesses",         new JArray(Witnesses)),
                    new JProperty("signatures",        new JArray(Signatures.Select(signature => signature.ToJSON()))));

    }

    /// <summary>
    /// An evidence record of a verified chain: its observation, its hash algorithm, until when it is protected, who signed
    /// it, and the decisions on its signatures.
    /// </summary>
    public sealed record EvidenceRecordDecision(UInt64                                      Sequence,
                                                String                                      RecordDigest,
                                                DateTimeOffset                              ObservedAt,
                                                String                                      FullRecordSHA512,
                                                String                                      HashAlgorithm,
                                                DateTimeOffset                              ProtectedThrough,
                                                ImmutableArray<String>                      Holders,
                                                ImmutableArray<String>                      Witnesses,
                                                ImmutableArray<EvidenceSignatureDecision>   Signatures)
    {

        /// <summary>
        /// Return the JSON representation of this record decision.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("sequence",          Sequence),
                    new JProperty("recordDigest",      RecordDigest),
                    new JProperty("observedAt",        ObservedAt.ToISO8601()),
                    new JProperty("fullRecordSHA512",  FullRecordSHA512),
                    new JProperty("hashAlgorithm",     HashAlgorithm),
                    new JProperty("protectedThrough",  ProtectedThrough.ToISO8601()),
                    new JProperty("holders",           new JArray(Holders)),
                    new JProperty("witnesses",         new JArray(Witnesses)),
                    new JProperty("signatures",        new JArray(Signatures.Select(signature => signature.ToJSON()))));

    }

    /// <summary>
    /// A verified long-term checkpoint evidence chain (WWCP_POI.TS VerifiedEvidenceChain).
    /// </summary>
    public sealed record VerifiedEvidenceChain(String                                       PolicyVersion,
                                               DateTimeOffset                               EvaluatedAt,
                                               ImmutableArray<EvidenceCheckpointDecision>   Checkpoints,
                                               ImmutableArray<EvidenceRecordDecision>       Records)
    {

        /// <summary>
        /// Return the JSON representation of this verified chain, as WWCP_POI.TS gives it.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("policyVersion",  PolicyVersion),
                    new JProperty("evaluatedAt",    EvaluatedAt.ToISO8601()),
                    new JProperty("checkpoints",    new JArray(Checkpoints.Select(checkpoint => checkpoint.ToJSON()))),
                    new JProperty("records",        new JArray(Records.    Select(record     => record.    ToJSON()))));

    }

    #endregion


    /// <summary>
    /// The strict local replay of a long-term checkpoint evidence chain (SPECIFICATION.md 14.13; WWCP_POI.TS
    /// verifyCheckpointEvidenceChain): checkpoints authorized under the local authority, a chain of evidence records
    /// renewing one another from sequence 0 on, each independently observed, and the lifetimes of their hash and
    /// signature algorithms of the local policy applied to every authenticated signature before its quorum is counted.
    /// </summary>
    public static class CheckpointEvidenceChain
    {

        #region Words

        /// <summary>No checkpoints or records, or not one observation per record.</summary>
        public const String ExpectedObservations      = "Expected checkpoints and one trusted observation per record!";

        /// <summary>A checkpoint entry that is none.</summary>
        public const String MissingCheckpoint         = "Missing checkpoint!";

        /// <summary>A record entry that is none.</summary>
        public const String MissingRecord             = "Missing record!";

        /// <summary>A record not of the sequence of its place.</summary>
        public const String UninterruptedEvidence     = "Expected uninterrupted evidence starting at sequence zero!";

        /// <summary>An observation that contradicts its record or the one before.</summary>
        public const String ContradictoryObservation  = "Missing or contradictory independent observation!";

        /// <summary>A checkpoint made after the first record.</summary>
        public const String EvidencePredates          = "Evidence predates the checkpoint!";

        /// <summary>A hash algorithm the policy does not allow then, or one not renewed in time.</summary>
        public const String HashOutsideLifetime       = "Hash outside its permitted lifetime!";

        /// <summary>A quorum the signatures the policy denied would have reached.</summary>
        public const String QuorumFailedAfterPolicy   = "Quorum failed after algorithm policy filtering!";

        #endregion

        #region (private) Verification, Decision

        private sealed record Verification(Boolean                  Verified,
                                           ImmutableArray<String>   Holders,
                                           ImmutableArray<String>   Witnesses,
                                           Boolean                  QuorumNotReached,
                                           String?                  ErrorResponse);

        private sealed record Decision(String                                      HashAlgorithm,
                                       DateTimeOffset                              ProtectedThrough,
                                       ImmutableArray<String>                      Holders,
                                       ImmutableArray<String>                      Witnesses,
                                       ImmutableArray<EvidenceSignatureDecision>   Signatures);

        #endregion


        #region TryVerify(Authority, Checkpoints, Chain, Observations, Policy, out Verified, out ErrorResponse)

        /// <summary>
        /// Verify the given long-term evidence chain of the given checkpoints under the given local authority, which fixes
        /// the clock and the trusted authority lineage. A refusal of a checkpoint or record is prefixed with
        /// "checkpoint {index}: " or "record {index}: ".
        /// </summary>
        /// <param name="Authority">The local authority: a trust context or a historical trust context.</param>
        /// <param name="Checkpoints">The checkpoints the chain preserves, in their order, with the operator of their time.</param>
        /// <param name="Chain">The evidence records, from sequence 0 on, with the operator of their time.</param>
        /// <param name="Observations">An independent observation of each record, in their order.</param>
        /// <param name="Policy">The local long-term verification policy.</param>
        /// <param name="Verified">The verified chain.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryVerify(IRoamingNetworkTrustAuthority                     Authority,
                                        IReadOnlyList<ArchiveCheckpointEvidence>          Checkpoints,
                                        IReadOnlyList<EvidenceChainEntry>                 Chain,
                                        IReadOnlyList<EvidenceObservation>                Observations,
                                        EvidenceChainPolicy                               Policy,
                                        [NotNullWhen(true)]  out VerifiedEvidenceChain?   Verified,
                                        [NotNullWhen(false)] out String?                  ErrorResponse)
        {

            Verified = null;

            if (Authority is null)
            {
                ErrorResponse = "Local authority required!";
                return false;
            }

            if (!HistoricalTrustContext.IsActive(Authority, out ErrorResponse))
                return false;

            var evaluatedAt = Authority.EvaluatedAt;

            if (Policy is null || !Policy.IsValid)
            {
                ErrorResponse = EvidenceChainPolicy.Invalid;
                return false;
            }

            if (Checkpoints is null || Chain is null || Observations is null ||
                Checkpoints.Count == 0 || Chain.Count == 0 || Chain.Count != Observations.Count)
            {
                ErrorResponse = ExpectedObservations;
                return false;
            }

            #region The checkpoints

            var checkpoints = new List<(RoamingNetworkCheckpoint Checkpoint, JToken? Operator)>(Checkpoints.Count);

            for (var i = 0; i < Checkpoints.Count; i++)
            {

                if (Checkpoints[i] is not ArchiveCheckpointEvidence entry)
                {
                    ErrorResponse = $"checkpoint {i}: {MissingCheckpoint}";
                    return false;
                }

                if (entry.Checkpoint is not JObject checkpointJSON)
                {
                    ErrorResponse = $"checkpoint {i}: The checkpoint must be a JSON object!";
                    return false;
                }

                if (!RoamingNetworkCheckpoint.TryParse(checkpointJSON, out var checkpoint, out var checkpointError))
                {
                    ErrorResponse = $"checkpoint {i}: {checkpointError}";
                    return false;
                }

                checkpoints.Add((checkpoint, entry.Operator));

            }

            var parsed = checkpoints.Select(entry => entry.Checkpoint).ToArray();

            if (!SessionPriceEvidence.TryVerifyCheckpointLine(parsed, out ErrorResponse))
                return false;

            if (Authority is HistoricalTrustContext historical &&
                !historical.HasContinuousAuthority(parsed.Select(checkpoint => checkpoint.CreatedAt).Append(evaluatedAt).Min(),
                                                   evaluatedAt,
                                                   out ErrorResponse))
            {
                return false;
            }

            #endregion

            #region The records and their observations

            var records          = new List<(CheckpointEvidenceRecord Record, JObject? Operator, DateTimeOffset ObservedAt, String FullRecordSHA512)>(Chain.Count);
            var lastObservation  = DateTimeOffset.MinValue;

            for (var i = 0; i < Chain.Count; i++)
            {

                if (Chain[i] is not EvidenceChainEntry entry)
                {
                    ErrorResponse = $"record {i}: {MissingRecord}";
                    return false;
                }

                if (!CheckpointEvidenceRecord.TryParse(entry.Record, out var record, out var recordError))
                {
                    ErrorResponse = $"record {i}: {recordError}";
                    return false;
                }

                if (record.Sequence != (UInt64) i)
                {
                    ErrorResponse = $"record {i}: {UninterruptedEvidence}";
                    return false;
                }

                var observation = Observations[i];

                if (observation is null                                ||
                    observation.ObservedAt > evaluatedAt               ||
                    observation.ObservedAt < record.CreatedAt          ||
                    observation.ObservedAt < lastObservation           ||
                    Convert.ToHexStringLower(SHA512.HashData(CanonicalJSON.ToUTF8Bytes((JObject) entry.Record!))) != observation.FullRecordSHA512)
                {
                    ErrorResponse = $"record {i}: {ContradictoryObservation}";
                    return false;
                }

                lastObservation = observation.ObservedAt;
                records.Add((record, entry.Operator as JObject, observation.ObservedAt, observation.FullRecordSHA512));

            }

            var first = records[0];

            #endregion

            var requiredWitnesses = (UInt32) Math.Min(Policy.RequiredWitnesses, UInt32.MaxValue);

            #region Each checkpoint under the policy

            var checkpointPolicy     = new HistoricalPolicy(Policy.Witnesses, requiredWitnesses, false, Policy.Revocations);
            var checkpointDecisions  = ImmutableArray.CreateBuilder<EvidenceCheckpointDecision>(checkpoints.Count);

            for (var i = 0; i < checkpoints.Count; i++)
            {

                var (checkpoint, checkpointOperator) = checkpoints[i];

                if (checkpoint.CreatedAt > first.Record.CreatedAt)
                {
                    ErrorResponse = $"checkpoint {i}: {EvidencePredates}";
                    return false;
                }

                if (!TryDecide(Policy,
                               checkpoint.IdentificationHash,
                               checkpoint.CreatedAt,
                               first.ObservedAt,
                               first.Record.CreatedAt,
                               constraint => AuthorizedCheckpoint.TryVerify(Authority, checkpoint, checkpointOperator, checkpointPolicy, constraint,
                                                                            out var authorized, out var quorumNotReached, out var error)
                                                 ? new Verification(true,  authorized.SignedBy, authorized.WitnessedBy, false, null)
                                                 : new Verification(false, [], [], quorumNotReached, error),
                               out var decision,
                               out var decisionError))
                {
                    ErrorResponse = $"checkpoint {i}: {decisionError}";
                    return false;
                }

                checkpointDecisions.Add(new EvidenceCheckpointDecision(checkpoint.Id.ToString(),
                                                                       decision.HashAlgorithm,
                                                                       decision.ProtectedThrough,
                                                                       decision.Holders,
                                                                       decision.Witnesses,
                                                                       decision.Signatures));

            }

            #endregion

            #region Each record under the policy

            var recordDecisions = ImmutableArray.CreateBuilder<EvidenceRecordDecision>(records.Count);

            for (var i = 0; i < records.Count; i++)
            {

                var (record, recordOperator, observedAt, fullRecordSHA512) = records[i];
                var through        = i + 1 < records.Count ? records[i + 1].ObservedAt : evaluatedAt;
                var previousRecord = i > 0 ? records[i - 1].Record : null;
                var recordPolicy   = new CheckpointEvidencePolicy(RequireOperatorQuorum: true,
                                                                  Witnesses:             Policy.Witnesses,
                                                                  RequiredWitnesses:     requiredWitnesses,
                                                                  Revocations:           Policy.Revocations,
                                                                  AcceptedAlgorithms:    [.. Policy.RecordAlgorithms],
                                                                  At:                    observedAt);

                if (!TryDecide(Policy,
                               record.HashAlgorithm,
                               record.CreatedAt,
                               through,
                               observedAt,
                               constraint => record.TryVerify(Authority, recordOperator, parsed, recordPolicy, constraint,
                                                              out var verified, out var quorumNotReached, out var error, previousRecord)
                                                 ? new Verification(true,  verified.SignedByHolders, verified.WitnessedBy, false, null)
                                                 : new Verification(false, [], [], quorumNotReached, error),
                               out var decision,
                               out var decisionError))
                {
                    ErrorResponse = $"record {i}: {decisionError}";
                    return false;
                }

                recordDecisions.Add(new EvidenceRecordDecision((UInt64) i,
                                                               record.Digest,
                                                               observedAt,
                                                               fullRecordSHA512,
                                                               decision.HashAlgorithm,
                                                               decision.ProtectedThrough,
                                                               decision.Holders,
                                                               decision.Witnesses,
                                                               decision.Signatures));

            }

            #endregion

            Verified       = new VerifiedEvidenceChain(Policy.Version,
                                                       evaluatedAt,
                                                       checkpointDecisions.MoveToImmutable(),
                                                       recordDecisions.    MoveToImmutable());
            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region (private static) LifetimeFailure(From, Until, RenewBefore, At, Through)

        /// <summary>
        /// Why an algorithm of the given lifetime does not count for evidence made at the given time and preserved through
        /// the given time, if it does not (WWCP_POI.TS lifetimeFailure).
        /// </summary>
        private static String? LifetimeFailure(DateTimeOffset?  From,
                                               DateTimeOffset?  Until,
                                               DateTimeOffset?  RenewBefore,
                                               DateTimeOffset   At,
                                               DateTimeOffset   Through)
        {

            if (From is null || Until is null || RenewBefore is null || At < From || At >= Until)
                return EvidenceSignatureDecision.AlgorithmInvalid;

            if (Through >= RenewBefore)
                return EvidenceSignatureDecision.RenewalOverdue;

            return null;

        }

        #endregion

        #region (private static) PublicKeyBytes(Key)

        /// <summary>
        /// The length of the public key a signature verifies with: 0x04 || x || y of an EC2 key, x of an OKP key, pub of
        /// an AKP key (WWCP_POI.TS verificationKeyLength).
        /// </summary>
        private static Int32 PublicKeyBytes(COSEKey Key)

            => Key.KeyType switch {
                   COSEKeyType.EC2  => 1 + (Key.X?.Length ?? 0) + (Key.Y?.Length ?? 0),
                   COSEKeyType.OKP  => Key.X?.  Length ?? 0,
                   COSEKeyType.AKP  => Key.Pub?.Length ?? 0,
                   _                => 0
               };

        #endregion

        #region (private static) TryDecide(Policy, HashAlgorithm, CreatedAt, Through, SignedBy, Verify, out Decision, out ErrorResponse)

        /// <summary>
        /// Apply the local lifetime policy to the hash algorithm and to each authenticated signature, before its quorum is
        /// counted (WWCP_POI.TS decide). The policy is blamed for a missed quorum only where the signatures it denied would
        /// have reached it.
        /// </summary>
        private static Boolean TryDecide(EvidenceChainPolicy                          Policy,
                                         ETagHashAlgorithm                            HashAlgorithm,
                                         DateTimeOffset                               CreatedAt,
                                         DateTimeOffset                               Through,
                                         DateTimeOffset                               SignedBy,
                                         Func<SignatureConstraint, Verification>      Verify,
                                         [NotNullWhen(true)]  out Decision?           Decision,
                                         [NotNullWhen(false)] out String?             ErrorResponse)
        {

            Decision = null;

            var hashName = HashAlgorithm.ToText();
            var hashRule = Policy.Hashes.TryGetValue(hashName, out var rule) ? rule : null;

            if (LifetimeFailure(hashRule?.From, hashRule?.Until, hashRule?.RenewBefore, CreatedAt, Through) is not null)
            {
                ErrorResponse = HashOutsideLifetime;
                return false;
            }

            var decisions = new List<EvidenceSignatureDecision>();

            Boolean constraint(String Algorithm, String KeyId, DateTimeOffset SignedAt, COSEKey Key)
            {

                var signatureRule   = Policy.Signatures.TryGetValue(Algorithm, out var found) ? found : null;
                var publicKeyBytes  = PublicKeyBytes(Key);
                var result          = SignedAt > SignedBy
                                          ? EvidenceSignatureDecision.AlgorithmInvalid
                                          : LifetimeFailure(signatureRule?.From, signatureRule?.Until, signatureRule?.RenewBefore, SignedAt, Through) ??
                                            (signatureRule is not null && publicKeyBytes < signatureRule.MinPublicKeyBytes
                                                 ? EvidenceSignatureDecision.KeyTooSmall
                                                 : EvidenceSignatureDecision.Eligible);

                decisions.Add(new EvidenceSignatureDecision(Algorithm, KeyId, SignedAt, publicKeyBytes, result));

                return result == EvidenceSignatureDecision.Eligible;

            }

            var verification = Verify(constraint);

            if (!verification.Verified)
            {

                if (verification.QuorumNotReached &&
                    decisions.Any(decision => decision.Result != EvidenceSignatureDecision.Eligible))
                {

                    var withoutPolicy = Verify((_, _, _, _) => true);

                    if (withoutPolicy.Verified)
                    {
                        ErrorResponse = QuorumFailedAfterPolicy;
                        return false;
                    }

                    if (!withoutPolicy.QuorumNotReached)
                    {
                        ErrorResponse = withoutPolicy.ErrorResponse ?? QuorumFailedAfterPolicy;
                        return false;
                    }

                }

                ErrorResponse = verification.ErrorResponse ?? QuorumFailedAfterPolicy;
                return false;

            }

            Decision       = new Decision(hashName,
                                          Through,
                                          verification.Holders,
                                          verification.Witnesses,
                                          [.. decisions]);
            ErrorResponse  = null;
            return true;

        }

        #endregion

    }

}

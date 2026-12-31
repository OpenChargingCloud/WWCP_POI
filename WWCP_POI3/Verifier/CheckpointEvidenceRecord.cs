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
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// One checkpoint entry bound inside a <see cref="CheckpointEvidenceRecord"/> (SPECIFICATION.md, section 14.13).
    /// </summary>
    public sealed record CheckpointEvidenceEntry(String                CheckpointId,
                                                 UInt64                Sequence,
                                                 String                CommitId,
                                                 ImmutableArray<ETag>  ETags,
                                                 String                FullCheckpointDigest,
                                                 JObject               JSON);

    /// <summary>
    /// One RNO or witness signature on a <see cref="CheckpointEvidenceRecord"/>.
    /// </summary>
    public sealed record CheckpointEvidenceSignature(String          Algorithm,
                                                     String          KeyId,
                                                     String          Role,
                                                     String?         Signer,
                                                     DateTimeOffset  SignedAt,
                                                     String          Value);

    /// <summary>
    /// Verification policy for <see cref="CheckpointEvidenceRecord.TryVerify"/>.
    /// </summary>
    /// <param name="RequireOperatorQuorum">Whether the record needs signatures of the RNO quorum.</param>
    /// <param name="Witnesses">The witnesses the verifier trusts.</param>
    /// <param name="RequiredWitnesses">How many trusted witnesses the record needs.</param>
    /// <param name="Revocations">Keys revoked from a point in time on.</param>
    /// <param name="AcceptedAlgorithms">The signature algorithms the verifier counts signatures of, besides the record
    /// listing them; <see cref="DefaultAcceptedAlgorithms"/> unless given (SPECIFICATION.md 14.13).</param>
    /// <param name="At">When the record is evaluated, e.g. when it was observed; the time of the authority unless given.</param>
    public sealed record CheckpointEvidencePolicy(Boolean                        RequireOperatorQuorum = true,
                                                  IReadOnlyList<TrustedWitness>? Witnesses             = null,
                                                  UInt32                         RequiredWitnesses     = 0,
                                                  IReadOnlyList<KeyRevocation>?  Revocations           = null,
                                                  IReadOnlyCollection<String>?   AcceptedAlgorithms    = null,
                                                  DateTimeOffset?                At                    = null)
    {

        /// <summary>
        /// The signature algorithms a verifier counts signatures of unless told otherwise: post-quantum ones only, as
        /// an evidence record outlives the classical algorithms it was made against (SPECIFICATION.md 14.13).
        /// </summary>
        public static readonly ImmutableArray<String> DefaultAcceptedAlgorithms = [ "ML-DSA-65", "ML-DSA-87" ];

        public Boolean IsRevoked(String KeyId, DateTimeOffset At)
            => Revocations?.Any(r => r.KeyId == KeyId && At >= r.InvalidFrom) == true;

        /// <summary>
        /// Whether the verifier counts signatures of the given algorithm.
        /// </summary>
        public Boolean Accepts(String Algorithm)
            => (AcceptedAlgorithms ?? DefaultAcceptedAlgorithms).Contains(Algorithm);

    }

    /// <summary>
    /// Verified post-quantum / hash-upgraded checkpoint evidence record (SPECIFICATION.md, section 14.13).
    /// </summary>
    public sealed record VerifiedCheckpointEvidenceRecord(CheckpointEvidenceRecord  Record,
                                                          String                    RecordDigest,
                                                          ImmutableArray<String>    SignedByHolders,
                                                          ImmutableArray<String>    WitnessedBy,
                                                          ImmutableArray<String>    VerifiedCheckpointIds);


    /// <summary>
    /// Post-quantum / stronger-hash archive evidence record (after RFC 4998) re-attesting historical checkpoints of
    /// <c>sourceEpoch</c> under <c>sha384</c>/<c>sha512</c> and post-quantum signature algorithms
    /// (SPECIFICATION.md, sections 11.6 point 1 and 14.13).
    /// </summary>
    public sealed class CheckpointEvidenceRecord
    {

        #region Data

        public const String JSONLDContext          = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/checkpointEvidenceRecord/v1";
        public const String SignatureJSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/checkpointEvidenceRecordSignature/v1";
        public const Int32  MaxSize                = 2 * 1024 * 1024;

        /// <summary>
        /// The post-quantum signature algorithms, one of which the signatureAlgorithms of every record names
        /// (SPECIFICATION.md 14.13).
        /// </summary>
        public static readonly ImmutableArray<String> PostQuantumAlgorithms = [ "ML-DSA-44", "ML-DSA-44-Ed25519", "ML-DSA-65", "ML-DSA-87" ];

        private String? digest;

        #endregion

        #region Properties

        public JObject                                      JSON                  { get; }
        public String                                       RoamingNetworkId      { get; }
        public UInt32                                       SourceEpoch           { get; }
        public UInt32                                       TargetEpoch           { get; }
        public UInt64                                       Sequence              { get; }
        public String?                                      PreviousRecordDigest  { get; }
        public ETagHashAlgorithm                            HashAlgorithm         { get; }
        public ImmutableArray<String>                       SignatureAlgorithms   { get; }
        public ImmutableArray<CheckpointEvidenceEntry>      Checkpoints           { get; }
        public String                                       ArchiveMerkleRoot     { get; }
        public UInt64                                       ArchiveSize           { get; }
        public DateTimeOffset                               CreatedAt             { get; }
        public ImmutableArray<CheckpointEvidenceSignature>  Signatures            { get; }

        /// <summary>
        /// Digest of <c>without(JSON, "signatures")</c> under <see cref="HashAlgorithm"/>, as lowercase hex (96 or 128 chars).
        /// </summary>
        public String Digest
            => digest ??= ComputeHashHex(HashAlgorithm, CanonicalJSON.ToUTF8Bytes(ContentJSON()));

        #endregion

        #region Constructor(s)

        private CheckpointEvidenceRecord(JObject                                      JSON,
                                         String                                       RoamingNetworkId,
                                         UInt32                                       SourceEpoch,
                                         UInt32                                       TargetEpoch,
                                         UInt64                                       Sequence,
                                         String?                                      PreviousRecordDigest,
                                         ETagHashAlgorithm                            HashAlgorithm,
                                         ImmutableArray<String>                       SignatureAlgorithms,
                                         ImmutableArray<CheckpointEvidenceEntry>      Checkpoints,
                                         String                                       ArchiveMerkleRoot,
                                         UInt64                                       ArchiveSize,
                                         DateTimeOffset                               CreatedAt,
                                         ImmutableArray<CheckpointEvidenceSignature>  Signatures)
        {
            this.JSON                  = JSON;
            this.RoamingNetworkId      = RoamingNetworkId;
            this.SourceEpoch           = SourceEpoch;
            this.TargetEpoch           = TargetEpoch;
            this.Sequence              = Sequence;
            this.PreviousRecordDigest  = PreviousRecordDigest;
            this.HashAlgorithm         = HashAlgorithm;
            this.SignatureAlgorithms   = SignatureAlgorithms;
            this.Checkpoints           = Checkpoints;
            this.ArchiveMerkleRoot     = ArchiveMerkleRoot;
            this.ArchiveSize           = ArchiveSize;
            this.CreatedAt             = CreatedAt;
            this.Signatures            = Signatures;
        }

        #endregion

        #region ContentJSON / GetSigningBytes / SignSignatureJSON

        public JObject ContentJSON()
        {
            var copy = (JObject) JSON.DeepClone();
            copy.Remove("signatures");
            return copy;
        }

        public static Byte[] GetSigningBytes(JObject         ContentWithContext,
                                             String          Algorithm,
                                             String          KeyId,
                                             String          Role,
                                             String?         Signer,
                                             DateTimeOffset  SignedAt)
        {
            var sigInput = new JObject(
                new JProperty("@context",       SignatureJSONLDContext),
                new JProperty("algorithm",      Algorithm),
                new JProperty("evidenceRecord", ContentWithContext.DeepClone()),
                new JProperty("keyId",          KeyId),
                new JProperty("role",           Role),
                new JProperty("signedAt",       SignedAt.ToISO8601())
            );
            if (!String.IsNullOrEmpty(Signer))
                sigInput["signer"] = Signer;

            return CanonicalJSON.ToUTF8Bytes(sigInput);
        }

        public static JObject BuildUnsignedContent(String                                   RoamingNetworkId,
                                                   UInt32                                   SourceEpoch,
                                                   UInt32                                   TargetEpoch,
                                                   UInt64                                   Sequence,
                                                   String?                                  PreviousRecordDigest,
                                                   ETagHashAlgorithm                        HashAlgorithm,
                                                   IEnumerable<String>                      SignatureAlgorithms,
                                                   IReadOnlyList<RoamingNetworkCheckpoint>  Checkpoints,
                                                   DateTimeOffset                           CreatedAt)
        {
            var orderedCps = Checkpoints.OrderBy(c => c.Sequence).ToArray();
            var entries    = new List<JObject>(orderedCps.Length);
            var leafHashes = new Byte[orderedCps.Length][];

            for (var i = 0; i < orderedCps.Length; i++)
            {
                var cp     = orderedCps[i];
                var fullCP = cp.ToJSON(Embedded: false);
                var cpDig  = ComputeHashHex(HashAlgorithm, CanonicalJSON.ToUTF8Bytes(fullCP));

                var entry = new JObject(
                    new JProperty("checkpointId",         cp.Id.ToString()),
                    new JProperty("commitId",             cp.CommitId.ToString()),
                    new JProperty("eTags",                new JArray(cp.ETags.Select(e => e.ToJSON()))),
                    new JProperty("fullCheckpointDigest", cpDig),
                    new JProperty("sequence",             cp.Sequence)
                );
                entries.Add(entry);
                leafHashes[i] = POIMerkleTree.LeafHash(HashAlgorithm, CanonicalJSON.ToUTF8Bytes(entry));
            }

            var merkleRoot = Convert.ToHexStringLower(POIMerkleTree.RootOfLeafHashes(HashAlgorithm, leafHashes));
            var sigAlgs    = SignatureAlgorithms.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var createdIso = DateTimeOffset.FromUnixTimeMilliseconds(CreatedAt.ToUnixTimeMilliseconds()).ToISO8601();

            var content = new JObject(
                new JProperty("@context",            JSONLDContext),
                new JProperty("roamingNetworkId",    RoamingNetworkId),
                new JProperty("sourceEpoch",         SourceEpoch),
                new JProperty("targetEpoch",         TargetEpoch),
                new JProperty("sequence",            Sequence)
            );

            if (PreviousRecordDigest is not null)
                content["previousRecordDigest"] = PreviousRecordDigest;

            content["hashAlgorithm"]       = HashAlgorithm.ToText();
            content["signatureAlgorithms"] = new JArray(sigAlgs);
            content["checkpoints"]         = new JArray(entries);
            content["archiveTree"]         = new JObject(
                new JProperty("@merkleRoot", merkleRoot),
                new JProperty("@size",       (UInt64) entries.Count)
            );
            content["createdAt"] = createdIso;

            return content;
        }

        public static JObject Sign(JObject                                ContentWithContext,
                                   Org.BouncyCastle.Crypto.AsymmetricKeyParameter PrivateKey,
                                   String                                 KeyId,
                                   COSEAlgorithm                          Algorithm,
                                   String                                 Role,
                                   String?                                Signer,
                                   DateTimeOffset                         SignedAt)
        {
            var signedIso = DateTimeOffset.FromUnixTimeMilliseconds(SignedAt.ToUnixTimeMilliseconds()).ToISO8601();
            var sigBytes  = Algorithm.Sign(GetSigningBytes(ContentWithContext, Algorithm.Name, KeyId, Role, Signer, DateTimeOffset.Parse(signedIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)), PrivateKey);

            var obj = new JObject(
                new JProperty("algorithm", Algorithm.Name),
                new JProperty("keyId",     KeyId),
                new JProperty("role",      Role)
            );
            if (!String.IsNullOrEmpty(Signer))
                obj["signer"] = Signer;
            obj["signedAt"] = signedIso;
            obj["value"]    = Convert.ToBase64String(sigBytes);
            return obj;
        }

        #endregion

        #region TryParse(Text / JSON)

        public static Boolean TryParse(String                                             Text,
                                       [NotNullWhen(true)]  out CheckpointEvidenceRecord? Record,
                                       [NotNullWhen(false)] out String?                   ErrorResponse)
        {
            Record = null;
            if (Text is null || System.Text.Encoding.UTF8.GetByteCount(Text) > MaxSize)
            {
                ErrorResponse = "Checkpoint evidence record exceeds maximum size!";
                return false;
            }

            try
            {
                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "A checkpoint evidence record must be a JSON object!";
                    return false;
                }
                return TryParse(json, out Record, out ErrorResponse);
            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }
        }

        public static Boolean TryParse(JToken?                                            JSON,
                                       [NotNullWhen(true)]  out CheckpointEvidenceRecord? Record,
                                       [NotNullWhen(false)] out String?                   ErrorResponse)
        {

            Record = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "A checkpoint evidence record must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "A checkpoint evidence record", out ErrorResponse,
                                              "@context", "roamingNetworkId", "sourceEpoch", "targetEpoch",
                                              "sequence", "previousRecordDigest", "hashAlgorithm", "signatureAlgorithms",
                                              "checkpoints", "archiveTree", "createdAt", "signatures"))
            {
                return false;
            }

            if (json["@context"]?.Type != JTokenType.String || json["@context"]!.Value<String>() != JSONLDContext)
            {
                ErrorResponse = $"The JSON-LD context of a checkpoint evidence record must be '{JSONLDContext}'!";
                return false;
            }

            var rnId = TextOf(json, "roamingNetworkId");
            if (!TrustListCuratorAnchor.IsValidPublicationId(rnId, 128))
            {
                ErrorResponse = "Invalid roamingNetworkId in checkpoint evidence record!";
                return false;
            }

            if (!TryParseInteger(json["sourceEpoch"], 1,           UInt32.MaxValue, out var sourceEpoch) ||
                !TryParseInteger(json["targetEpoch"], sourceEpoch, UInt32.MaxValue, out var targetEpoch))
            {
                ErrorResponse = "Invalid sourceEpoch / targetEpoch in checkpoint evidence record!";
                return false;
            }

            if (!TryParseInteger(json["sequence"], 0, Int64.MaxValue, out var sequence))
            {
                ErrorResponse = "Invalid sequence in checkpoint evidence record!";
                return false;
            }

            var hashAlgText = TextOf(json, "hashAlgorithm");
            if (!ETagHashAlgorithmExtensions.TryParse(hashAlgText ?? "", out var hashAlg) ||
                hashAlg is not (ETagHashAlgorithm.SHA384 or ETagHashAlgorithm.SHA512))
            {
                ErrorResponse = "Checkpoint evidence record hashAlgorithm must be sha384 or sha512!";
                return false;
            }

            var expectedHexLen = hashAlg == ETagHashAlgorithm.SHA384 ? 96 : 128;

            String? prevDigest = null;
            if (json["previousRecordDigest"] is JToken prevTok)
            {
                if (prevTok.Type != JTokenType.String || !IsLowerHex(prevTok.Value<String>(), expectedHexLen))
                {
                    ErrorResponse = "Invalid previousRecordDigest in checkpoint evidence record!";
                    return false;
                }
                prevDigest = prevTok.Value<String>()!;
            }

            if ((sequence == 0) != (prevDigest is null))
            {
                ErrorResponse = "Initial evidence record (sequence 0) omits previousRecordDigest; renewals (sequence >= 1) require it!";
                return false;
            }

            if (json["signatureAlgorithms"] is not JArray sigAlgArr || sigAlgArr.Count is < 1 or > 8)
            {
                ErrorResponse = "Checkpoint evidence record signatureAlgorithms must hold 1 to 8 algorithms!";
                return false;
            }

            var sigAlgsBuilder = ImmutableArray.CreateBuilder<String>(sigAlgArr.Count);
            String? prevAlg = null;
            foreach (var algTok in sigAlgArr)
            {
                if (algTok.Type != JTokenType.String ||
                    algTok.Value<String>() is not String algName ||
                    !COSEAlgorithm.TryParse(algName, out var parsedAlg) ||
                    parsedAlg.Name != algName ||
                    !parsedAlg.IsSupportedForSigning ||
                    (prevAlg is not null && String.CompareOrdinal(prevAlg, algName) >= 0))
                {
                    ErrorResponse = "Checkpoint evidence record signatureAlgorithms must be strictly ordered canonical COSE signing algorithms!";
                    return false;
                }
                prevAlg = algName;
                sigAlgsBuilder.Add(algName);
            }

            if (!sigAlgsBuilder.Any(PostQuantumAlgorithms.Contains))
            {
                ErrorResponse = $"Checkpoint evidence record signatureAlgorithms must name a post-quantum algorithm ({String.Join(", ", PostQuantumAlgorithms)})!";
                return false;
            }

            if (json["checkpoints"] is not JArray cpArr || cpArr.Count is < 1 or > 1024)
            {
                ErrorResponse = "Checkpoint evidence record checkpoints must hold 1 to 1024 entries!";
                return false;
            }

            var entriesBuilder = ImmutableArray.CreateBuilder<CheckpointEvidenceEntry>(cpArr.Count);
            var leafHashes     = new Byte[cpArr.Count][];
            Int64 prevCpSeq    = -1;

            for (var i = 0; i < cpArr.Count; i++)
            {
                if (cpArr[i] is not JObject eObj ||
                    !HistoricalMeterEvidence.Only(eObj, "A checkpoint evidence entry", out ErrorResponse,
                                                  "checkpointId", "sequence", "commitId", "eTags", "fullCheckpointDigest"))
                {
                    ErrorResponse ??= $"Checkpoint evidence entry {i} must be a JSON object!";
                    return false;
                }

                var cpId  = TextOf(eObj, "checkpointId");
                var cmtId = TextOf(eObj, "commitId");
                var fDig  = TextOf(eObj, "fullCheckpointDigest");

                if (!IsValidHexId(cpId) || !IsValidHexId(cmtId) || !IsLowerHex(fDig, expectedHexLen) ||
                    !TryParseInteger(eObj["sequence"], 0, Int64.MaxValue, out var cpSeq) ||
                    eObj["eTags"] is not JArray etagsArr || etagsArr.Count == 0)
                {
                    ErrorResponse = $"Invalid fields on checkpoint evidence entry {i}!";
                    return false;
                }

                if (cpSeq <= prevCpSeq)
                {
                    ErrorResponse = "Checkpoint evidence entries must be strictly ordered by checkpoint sequence!";
                    return false;
                }
                prevCpSeq = cpSeq;

                var etagsBuilder = ImmutableArray.CreateBuilder<ETag>(etagsArr.Count);
                foreach (var etTok in etagsArr)
                {
                    if (!TryParseHexETag(etTok, out var et, out ErrorResponse))
                        return false;
                    etagsBuilder.Add(et);
                }

                var clonedEntry = (JObject) eObj.DeepClone();
                leafHashes[i]   = POIMerkleTree.LeafHash(hashAlg, CanonicalJSON.ToUTF8Bytes(clonedEntry));
                entriesBuilder.Add(new CheckpointEvidenceEntry(cpId!, (UInt64) cpSeq, cmtId!, etagsBuilder.MoveToImmutable(), fDig!, clonedEntry));
            }

            if (json["archiveTree"] is not JObject treeObj ||
                !HistoricalMeterEvidence.Only(treeObj, "An archiveTree", out ErrorResponse, "@merkleRoot", "@size") ||
                treeObj["@merkleRoot"]?.Type != JTokenType.String ||
                !IsLowerHex(treeObj["@merkleRoot"]!.Value<String>(), expectedHexLen) ||
                !TryParseInteger(treeObj["@size"], cpArr.Count, cpArr.Count, out _))
            {
                ErrorResponse ??= "Invalid archiveTree in checkpoint evidence record!";
                return false;
            }

            var expectedRoot = Convert.ToHexStringLower(POIMerkleTree.RootOfLeafHashes(hashAlg, leafHashes));
            var declaredRoot = treeObj["@merkleRoot"]!.Value<String>()!;
            if (declaredRoot != expectedRoot)
            {
                ErrorResponse = "Checkpoint evidence record archiveTree @merkleRoot does not match its checkpoints!";
                return false;
            }

            if (!TryParseIsoTimestamp(json["createdAt"], out var createdAt))
            {
                ErrorResponse = "Invalid createdAt timestamp in checkpoint evidence record!";
                return false;
            }

            if (json["signatures"] is not JArray sigsArr || sigsArr.Count is < 1 or > 32)
            {
                ErrorResponse = "Checkpoint evidence record signatures must hold 1 to 32 entries!";
                return false;
            }

            var sigsBuilder = ImmutableArray.CreateBuilder<CheckpointEvidenceSignature>(sigsArr.Count);
            var seenSigRole = new HashSet<(String KeyId, String Role)>();

            foreach (var sTok in sigsArr)
            {
                if (sTok is not JObject sObj ||
                    !HistoricalMeterEvidence.Only(sObj, "A checkpoint evidence record signature", out ErrorResponse,
                                                  "algorithm", "keyId", "role", "signer", "signedAt", "value"))
                {
                    ErrorResponse ??= "Each signature must be a JSON object!";
                    return false;
                }

                var alg    = TextOf(sObj, "algorithm");
                var keyId  = TextOf(sObj, "keyId");
                var role   = TextOf(sObj, "role");
                var signer = TextOf(sObj, "signer");
                var val    = TextOf(sObj, "value");

                if (String.IsNullOrWhiteSpace(alg) || !IsLowerHex(keyId, 64) || String.IsNullOrWhiteSpace(role) ||
                    String.IsNullOrWhiteSpace(val) || !TryParseIsoTimestamp(sObj["signedAt"], out var sigAt) ||
                    (sObj["signer"] is JToken { Type: not JTokenType.Null } && !TrustListCuratorAnchor.IsValidPublicationId(signer, 128)))
                {
                    ErrorResponse = "Invalid signature fields on checkpoint evidence record!";
                    return false;
                }

                if (!seenSigRole.Add((keyId!, role!)))
                {
                    ErrorResponse = "Duplicate (keyId, role) signature on checkpoint evidence record!";
                    return false;
                }

                sigsBuilder.Add(new CheckpointEvidenceSignature(alg!, keyId!, role!, signer, sigAt, val!));
            }

            Record = new CheckpointEvidenceRecord(
                (JObject) json.DeepClone(),
                rnId!,
                (UInt32) sourceEpoch,
                (UInt32) targetEpoch,
                (UInt64) sequence,
                prevDigest,
                hashAlg,
                sigAlgsBuilder.MoveToImmutable(),
                entriesBuilder.MoveToImmutable(),
                declaredRoot,
                (UInt64) cpArr.Count,
                createdAt,
                sigsBuilder.MoveToImmutable()
            );
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryVerify(...)

        public Boolean TryVerify(IRoamingNetworkTrustAuthority                              Authority,
                                 JObject?                                                   TargetOperator,
                                 IReadOnlyList<RoamingNetworkCheckpoint>                    CheckpointsToVerify,
                                 CheckpointEvidencePolicy?                                  Policy,
                                 [NotNullWhen(true)]  out VerifiedCheckpointEvidenceRecord? Verified,
                                 [NotNullWhen(false)] out String?                           ErrorResponse,
                                 CheckpointEvidenceRecord?                                  PreviousRecord = null)

            => TryVerify(Authority, TargetOperator, CheckpointsToVerify, Policy, null, out Verified, out _, out ErrorResponse, PreviousRecord);


        /// <summary>
        /// Verify the record as the public TryVerify does, counting a verified signature only where the given
        /// constraint allows it, and telling whether it was refused for its quorum.
        /// </summary>
        internal Boolean TryVerify(IRoamingNetworkTrustAuthority                              Authority,
                                   JObject?                                                   TargetOperator,
                                   IReadOnlyList<RoamingNetworkCheckpoint>                    CheckpointsToVerify,
                                   CheckpointEvidencePolicy?                                  Policy,
                                   SignatureConstraint?                                       Constraint,
                                   [NotNullWhen(true)]  out VerifiedCheckpointEvidenceRecord? Verified,
                                   out Boolean                                                QuorumNotReached,
                                   [NotNullWhen(false)] out String?                           ErrorResponse,
                                   CheckpointEvidenceRecord?                                  PreviousRecord = null)
        {

            Verified          = null;
            QuorumNotReached  = false;
            ErrorResponse     = null;
            var policy        = Policy ?? new CheckpointEvidencePolicy();
            var evaluatedAt   = policy.At ?? Authority.EvaluatedAt;

            if (!HistoricalTrustContext.IsActive(Authority, out ErrorResponse))
                return false;

            if (RoamingNetworkId != Authority.RoamingNetworkId.ToString())
            {
                ErrorResponse = "Checkpoint evidence record belongs to a different roaming network!";
                return false;
            }

            if (CreatedAt > evaluatedAt)
            {
                ErrorResponse = "Checkpoint evidence record createdAt is in the future!";
                return false;
            }

            if (!SignatureAlgorithms.Any(policy.Accepts))
            {
                ErrorResponse = $"Checkpoint evidence record accepts none of the signature algorithms of the verifier ({String.Join(", ", (policy.AcceptedAlgorithms ?? CheckpointEvidencePolicy.DefaultAcceptedAlgorithms).Order(StringComparer.Ordinal))})!";
                return false;
            }

            if (Sequence > 0)
            {
                if (PreviousRecord is null)
                {
                    ErrorResponse = "Renewal evidence record (sequence >= 1) requires the previous evidence record!";
                    return false;
                }

                var expectedPrevDigest = ComputeHashHex(HashAlgorithm, CanonicalJSON.ToUTF8Bytes(PreviousRecord.ContentJSON()));
                if (PreviousRecord.RoamingNetworkId != RoamingNetworkId ||
                    Sequence != PreviousRecord.Sequence + 1 ||
                    PreviousRecordDigest != expectedPrevDigest ||
                    CreatedAt < PreviousRecord.CreatedAt ||
                    TargetEpoch < PreviousRecord.TargetEpoch)
                {
                    ErrorResponse = "Renewal evidence record does not validly chain from previous evidence record!";
                    return false;
                }
            }

            if (CheckpointsToVerify is null || CheckpointsToVerify.Count == 0)
            {
                ErrorResponse = "At least one checkpoint must be supplied to verify against the evidence record!";
                return false;
            }

            var entryById  = Checkpoints.ToDictionary(e => e.CheckpointId, StringComparer.Ordinal);
            var verifiedIds = ImmutableArray.CreateBuilder<String>(CheckpointsToVerify.Count);

            foreach (var cp in CheckpointsToVerify)
            {
                var cpId = cp.Id.ToString();
                if (!entryById.TryGetValue(cpId, out var entry))
                {
                    ErrorResponse = $"Checkpoint '{cpId}' is not bound in this checkpoint evidence record!";
                    return false;
                }

                var actualFullDigest = ComputeHashHex(HashAlgorithm, CanonicalJSON.ToUTF8Bytes(cp.ToJSON(Embedded: false)));
                if (cp.RoamingNetworkId.ToString() != RoamingNetworkId ||
                    cp.Epoch                       != SourceEpoch      ||
                    cp.Sequence                    != entry.Sequence   ||
                    cp.CommitId.ToString()         != entry.CommitId   ||
                    !cp.ETags.SequenceEqual(entry.ETags)               ||
                    actualFullDigest               != entry.FullCheckpointDigest)
                {
                    ErrorResponse = $"Checkpoint '{cpId}' fullCheckpointDigest mismatch in checkpoint evidence record!";
                    return false;
                }

                verifiedIds.Add(cpId);
            }

            var contentWithContext = ContentJSON();
            var holders            = new HashSet<String>(StringComparer.Ordinal);
            var witnesses          = new HashSet<String>(StringComparer.Ordinal);
            var witnessKeys        = new HashSet<String>(StringComparer.Ordinal);
            var requiredHolders    = (Int32) Authority.RequiredConsensus;

            foreach (var sig in Signatures)
            {
                if (!SignatureAlgorithms.Contains(sig.Algorithm) ||
                    !policy.Accepts(sig.Algorithm)               ||
                    sig.SignedAt < CreatedAt                     ||
                    sig.SignedAt > evaluatedAt                   ||
                    policy.IsRevoked(sig.KeyId, sig.SignedAt))
                {
                    continue;
                }

                var signingBytes = GetSigningBytes(contentWithContext, sig.Algorithm, sig.KeyId, sig.Role, sig.Signer, sig.SignedAt);

                if (sig.Role == RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                {
                    if (TargetOperator is null ||
                        !HistoricalTrustContext.TryGetOperatorContext(Authority, TargetOperator, sig.SignedAt, out var ctx, out _) ||
                        ctx is null)
                    {
                        continue;
                    }

                    requiredHolders = Math.Max(requiredHolders, ctx.RequiredConsensus);

                    if (RoamingNetworkOperatorTrust.TryCreate(ctx, TargetOperator, out var trust, out _) &&
                        trust is not null &&
                        trust.CertificateOf(sig.Role, sig.KeyId, sig.SignedAt) is RoamingNetworkSigningKeyCertificate cert &&
                        !policy.IsRevoked(cert.KeyId, sig.SignedAt) &&
                        trust.HolderOf(cert) is String holder &&
                        VerifyRawSignature(sig.Algorithm, cert.SigningKey, signingBytes, sig.Value) &&
                        (Constraint is null || Constraint(sig.Algorithm, sig.KeyId, sig.SignedAt, cert.SigningKey.Key)))
                    {
                        holders.Add(holder);
                    }
                }
                else if (sig.Role == RoamingNetworkCommitSignatureRoles.Witness)
                {
                    if (policy.Witnesses?.FirstOrDefault(w => w.Witness == sig.Signer && w.Key.Id == sig.KeyId) is TrustedWitness wit &&
                        wit.Key.IsValidAt(sig.SignedAt)        &&
                        wit.Key.MaySign(POIKeyUsages.Party)    &&
                        !witnessKeys.Contains(wit.Key.Id)      &&
                        VerifyRawSignature(sig.Algorithm, wit.Key, signingBytes, sig.Value) &&
                        (Constraint is null || Constraint(sig.Algorithm, sig.KeyId, sig.SignedAt, wit.Key.Key)))
                    {
                        witnesses.  Add(wit.Witness);
                        witnessKeys.Add(wit.Key.Id);
                    }
                }
            }

            if (policy.RequireOperatorQuorum && holders.Count < requiredHolders)
            {
                QuorumNotReached = true;
                ErrorResponse = $"Checkpoint evidence record carries {holders.Count} RNO holder signature(s), requiring {requiredHolders}!";
                return false;
            }

            if (witnesses.Count < policy.RequiredWitnesses ||
                (!policy.RequireOperatorQuorum && policy.RequiredWitnesses == 0 && holders.Count == 0 && witnesses.Count == 0))
            {
                QuorumNotReached = true;
                ErrorResponse = $"Checkpoint evidence record is witnessed by {witnesses.Count} trusted witness(es), requiring {policy.RequiredWitnesses}!";
                return false;
            }

            if (!HistoricalTrustContext.IsActive(Authority, out ErrorResponse))
                return false;

            Verified = new VerifiedCheckpointEvidenceRecord(
                this,
                Digest,
                [ .. holders.  Order(StringComparer.Ordinal) ],
                [ .. witnesses.Order(StringComparer.Ordinal) ],
                verifiedIds.MoveToImmutable()
            );
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region Helpers

        internal static String ComputeHashHex(ETagHashAlgorithm Algorithm, Byte[] Data)
            => Algorithm switch {
                   ETagHashAlgorithm.SHA384 => Convert.ToHexStringLower(SHA384.HashData(Data)),
                   ETagHashAlgorithm.SHA512 => Convert.ToHexStringLower(SHA512.HashData(Data)),
                   _                        => Convert.ToHexStringLower(SHA256.HashData(Data))
               };

        internal static Boolean VerifyRawSignature(String Algorithm, POIPublicKey Key, Byte[] Bytes, String Value)
        {
            try
            {
                if (!COSEAlgorithm.TryParse(Algorithm, out var coseAlg) || coseAlg.Name != Algorithm)
                    return false;
                var sigBytes = Convert.FromBase64String(Value);
                if (sigBytes.Length == 0 || Convert.ToBase64String(sigBytes) != Value)
                    return false;
                return coseAlg.Verify(Bytes, sigBytes, Key.Key.ToPublicKey(), out _);
            }
            catch
            {
                return false;
            }
        }

        internal static Boolean TryParseHexETag(JToken                           Token,
                                                out ETag                         Value,
                                                [NotNullWhen(false)] out String? ErrorResponse)
        {
            try
            {
                Value         = ETag.ParseHex(Token);
                ErrorResponse = null;
                return true;
            }
            catch (Exception ex)
            {
                Value         = default;
                ErrorResponse = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// The given property where it is a text: Value&lt;String&gt;() makes one of a number or a boolean, and throws on an
        /// object.
        /// </summary>
        internal static String? TextOf(JObject JSON, String Property)

            => JSON[Property] is JValue { Type: JTokenType.String } text
                   ? text.Value<String>()
                   : null;

        /// <summary>
        /// Try to parse an integer within the given limits: Newtonsoft reads one beyond 64 bits as a BigInteger, which
        /// Value&lt;Int64&gt;() throws on, and a cast to fewer bits makes another number of one beyond them.
        /// </summary>
        internal static Boolean TryParseInteger(JToken? Token, Int64 Min, Int64 Max, out Int64 Value)
        {

            Value = 0;

            if (Token is not JValue { Type: JTokenType.Integer } integer)
                return false;

            // Of any integer type: JSON not read, but made here, holds those of the properties it was made of, e.g. a Byte.
            var number = integer.Value is BigInteger given
                             ? given
                             : new BigInteger(Convert.ToDecimal(integer.Value, CultureInfo.InvariantCulture));

            if (number < Min || number > Max)
                return false;

            Value = (Int64) number;
            return true;

        }

        internal static Boolean IsLowerHex(String? Text, Int32 ExactHexChars)
        {
            if (Text is null || Text.Length != ExactHexChars)
                return false;
            foreach (var c in Text)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            return true;
        }

        internal static Boolean IsValidHexId(String? Text)
            => IsLowerHex(Text, 64) || IsLowerHex(Text, 96) || IsLowerHex(Text, 128);

        internal static Boolean TryParseIsoTimestamp(JToken? Token, out DateTimeOffset Timestamp)
        {
            Timestamp = default;
            if (Token?.Type != JTokenType.String ||
                Token.Value<String>() is not String text ||
                !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ||
                parsed.ToISO8601() != text)
            {
                return false;
            }
            Timestamp = parsed;
            return true;
        }

        #endregion

    }

}

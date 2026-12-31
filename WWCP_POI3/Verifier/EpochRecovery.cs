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
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Anchor checkpoint reference bound by an <see cref="EpochRecovery"/> ceremony (SPECIFICATION.md, section 14.14).
    /// </summary>
    public sealed record EpochRecoveryAnchorRef(String                CheckpointId,
                                                UInt64                Sequence,
                                                String                CommitId,
                                                UInt64                Revision,
                                                ImmutableArray<ETag>  ETags);

    /// <summary>
    /// Surviving pre-loss RNO identity-key signature on an <see cref="EpochRecovery"/> ceremony.
    /// </summary>
    public sealed record SurvivingHolderSignature(String  Algorithm,
                                                  String  KeyId,
                                                  String  Value);

    /// <summary>
    /// Witness co-signature on an <see cref="EpochRecovery"/> ceremony.
    /// </summary>
    public sealed record RecoveryWitnessSignature(String          Witness,
                                                  String          Algorithm,
                                                  String          KeyId,
                                                  DateTimeOffset  SignedAt,
                                                  String          Value);

    /// <summary>
    /// Trusted witness with optional organization name for Sybil-resistant recovery witness quorum counting.
    /// </summary>
    public sealed record RecoveryTrustedWitness(String        Witness,
                                                POIPublicKey  Key,
                                                String?       Organization = null);

    /// <summary>
    /// Verification policy for <see cref="EpochRecovery.TryVerify"/> (SPECIFICATION.md, section 14.14): the trusted
    /// witnesses, and the time the recovery is verified at, which its signedAt ... validUntil must enclose.
    /// </summary>
    public sealed record EpochRecoveryPolicy(IReadOnlyList<RecoveryTrustedWitness>  Witnesses,
                                             DateTimeOffset                         At,
                                             IReadOnlyList<POIPublicKey>?           OldIdentityKeys          = null,
                                             Int32                                  RequiredAnchorWitnesses  = 2,
                                             Int32                                  RequiredRecoveryWitnesses = 2,
                                             Int32                                  RequiredSurvivingHolders = 1,
                                             Boolean                                AllowZeroSurvivingHolders = false);

    /// <summary>
    /// Review-before-trust output of <see cref="EpochRecovery.TryVerify"/>: proves witness-anchored continuity up to
    /// <see cref="EpochRecovery.AnchorCheckpoint"/> without silently overriding local trust!
    /// </summary>
    public sealed record VerifiedEpochRecovery(EpochRecovery              Recovery,
                                               String                     RecoveryDigest,
                                               String                     OldPolicyId,
                                               String                     NewPolicyId,
                                               RoamingNetworkTrustAnchor  NewAnchor,
                                               ImmutableArray<Int32>      SignedBySurvivingHolderIndices,
                                               ImmutableArray<String>     SignedByWitnesses,
                                               ImmutableArray<String>     AnchorWitnessedBy);


    /// <summary>
    /// Emergency epoch recovery ceremony when a majority of RNO identity keys is lost and the RNO cannot sign a
    /// <c>final</c> checkpoint of <c>abandonedEpoch</c> (SPECIFICATION.md, sections 11.6 point 2 and 14.14).
    /// </summary>
    public sealed class EpochRecovery
    {

        #region Data

        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/epochRecovery/v1";
        public const Int32  MaxSize       = 2 * 1024 * 1024;

        private String? digest;

        #endregion

        #region Properties

        public JObject                                   JSON                        { get; }
        public String                                    RoamingNetworkId            { get; }
        public UInt32                                    AbandonedEpoch              { get; }
        public RoamingNetworkEpoch                       NewEpoch                    { get; }
        public EpochRecoveryAnchorRef                    AnchorCheckpoint            { get; }
        public RoamingNetworkTrustAnchor                 NewAnchor                   { get; }
        public RoamingNetworkCommit                      RecoveryGenesis             { get; }
        public JObject                                   NewOperator                 { get; }
        public String                                    Reason                      { get; }
        public DateTimeOffset                            SignedAt                    { get; }
        public DateTimeOffset                            ValidUntil                  { get; }
        public ImmutableArray<SurvivingHolderSignature>  SurvivingHolderSignatures   { get; }
        public ImmutableArray<RecoveryWitnessSignature>  WitnessSignatures           { get; }

        public String Digest
            => digest ??= Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(ContentJSON())));

        #endregion

        #region Constructor(s)

        private EpochRecovery(JObject                                   JSON,
                              String                                    RoamingNetworkId,
                              UInt32                                    AbandonedEpoch,
                              RoamingNetworkEpoch                       NewEpoch,
                              EpochRecoveryAnchorRef                    AnchorCheckpoint,
                              RoamingNetworkTrustAnchor                 NewAnchor,
                              RoamingNetworkCommit                      RecoveryGenesis,
                              JObject                                   NewOperator,
                              String                                    Reason,
                              DateTimeOffset                            SignedAt,
                              DateTimeOffset                            ValidUntil,
                              ImmutableArray<SurvivingHolderSignature>  SurvivingHolderSignatures,
                              ImmutableArray<RecoveryWitnessSignature>  WitnessSignatures)
        {
            this.JSON                       = JSON;
            this.RoamingNetworkId           = RoamingNetworkId;
            this.AbandonedEpoch             = AbandonedEpoch;
            this.NewEpoch                   = NewEpoch;
            this.AnchorCheckpoint           = AnchorCheckpoint;
            this.NewAnchor                  = NewAnchor;
            this.RecoveryGenesis            = RecoveryGenesis;
            this.NewOperator                = NewOperator;
            this.Reason                     = Reason;
            this.SignedAt                   = SignedAt;
            this.ValidUntil                 = ValidUntil;
            this.SurvivingHolderSignatures  = SurvivingHolderSignatures;
            this.WitnessSignatures          = WitnessSignatures;
        }

        #endregion

        #region ContentJSON / Signing Helpers

        public JObject ContentJSON()
        {
            var copy = (JObject) JSON.DeepClone();
            copy.Remove("survivingHolderSignatures");
            copy.Remove("witnessSignatures");
            return copy;
        }

        public static Byte[] GetSurvivingHolderSigningBytes(JObject ContentWithContext, String Algorithm, String KeyId)
        {
            var obj = (JObject) ContentWithContext.DeepClone();
            obj["algorithm"] = Algorithm;
            obj["keyId"]     = KeyId;
            obj["role"]      = "survivingHolder";
            return CanonicalJSON.ToUTF8Bytes(obj);
        }

        public static Byte[] GetWitnessSigningBytes(JObject ContentWithContext, String Witness, String Algorithm, String KeyId, DateTimeOffset SignedAt)
        {
            var obj = (JObject) ContentWithContext.DeepClone();
            obj["algorithm"] = Algorithm;
            obj["keyId"]     = KeyId;
            obj["role"]      = "witness";
            obj["signedAt"]  = SignedAt.ToISO8601();
            obj["witness"]   = Witness;
            return CanonicalJSON.ToUTF8Bytes(obj);
        }

        #endregion

        #region TryParse(Text / JSON)

        public static Boolean TryParse(String                                   Text,
                                       [NotNullWhen(true)]  out EpochRecovery?  Recovery,
                                       [NotNullWhen(false)] out String?         ErrorResponse)
        {
            Recovery      = null;
            ErrorResponse = null;
            if (Text is null || System.Text.Encoding.UTF8.GetByteCount(Text) > MaxSize)
            {
                ErrorResponse = "Epoch recovery document exceeds maximum size!";
                return false;
            }

            try
            {
                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "An epoch recovery document must be a JSON object!";
                    return false;
                }
                return TryParse(json, out Recovery, out ErrorResponse);
            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }
        }

        public static Boolean TryParse(JToken?                                  JSON,
                                       [NotNullWhen(true)]  out EpochRecovery?  Recovery,
                                       [NotNullWhen(false)] out String?         ErrorResponse)
        {

            Recovery      = null;
            ErrorResponse = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "An epoch recovery document must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "An epoch recovery document", out ErrorResponse,
                                              "@context", "roamingNetworkId", "abandonedEpoch", "newEpoch",
                                              "anchorCheckpoint", "newAnchor", "recoveryGenesis", "newOperator",
                                              "reason", "signedAt", "validUntil",
                                              "survivingHolderSignatures", "witnessSignatures"))
            {
                return false;
            }

            if (json["@context"]?.Type != JTokenType.String || json["@context"]!.Value<String>() != JSONLDContext)
            {
                ErrorResponse = $"The JSON-LD context of an epoch recovery document must be '{JSONLDContext}'!";
                return false;
            }

            var rnId = CheckpointEvidenceRecord.TextOf(json, "roamingNetworkId");
            if (!TrustListCuratorAnchor.IsValidPublicationId(rnId, 128))
            {
                ErrorResponse = "Invalid roamingNetworkId in epoch recovery document!";
                return false;
            }

            // An epoch follows the abandoned one.
            if (!CheckpointEvidenceRecord.TryParseInteger(json["abandonedEpoch"], 1, UInt32.MaxValue - 1, out var abandonedEpoch))
            {
                ErrorResponse = "Invalid abandonedEpoch in epoch recovery document!";
                return false;
            }

            if (!RoamingNetworkEpoch.TryParse(json["newEpoch"], out var newEpoch, out ErrorResponse, What: "Epoch recovery newEpoch") || newEpoch is null)
            {
                ErrorResponse ??= "Invalid newEpoch in epoch recovery document!";
                return false;
            }

            if (newEpoch.Number != abandonedEpoch + 1)
            {
                ErrorResponse = "Epoch recovery newEpoch must equal abandonedEpoch + 1!";
                return false;
            }

            if (json["anchorCheckpoint"] is not JObject acpObj ||
                !HistoricalMeterEvidence.Only(acpObj, "An anchorCheckpoint reference", out ErrorResponse,
                                              "checkpointId", "sequence", "commitId", "revision", "eTags"))
            {
                ErrorResponse ??= "Invalid anchorCheckpoint in epoch recovery document!";
                return false;
            }

            var acpId  = CheckpointEvidenceRecord.TextOf(acpObj, "checkpointId");
            var acmtId = CheckpointEvidenceRecord.TextOf(acpObj, "commitId");
            if (!CheckpointEvidenceRecord.IsValidHexId(acpId) ||
                !CheckpointEvidenceRecord.IsValidHexId(acmtId) ||
                !CheckpointEvidenceRecord.TryParseInteger(acpObj["sequence"], 0, Int64.MaxValue, out var anchorSequence) ||
                !CheckpointEvidenceRecord.TryParseInteger(acpObj["revision"], 0, Int64.MaxValue, out var anchorRevision) ||
                acpObj["eTags"] is not JArray aetArr || aetArr.Count == 0)
            {
                ErrorResponse = "Invalid anchorCheckpoint fields in epoch recovery document!";
                return false;
            }

            var aetBuilder = ImmutableArray.CreateBuilder<ETag>(aetArr.Count);
            foreach (var etTok in aetArr)
            {
                if (!CheckpointEvidenceRecord.TryParseHexETag(etTok, out var et, out ErrorResponse))
                    return false;
                aetBuilder.Add(et);
            }
            var anchorRef = new EpochRecoveryAnchorRef(acpId!, (UInt64) anchorSequence, acmtId!, (UInt64) anchorRevision, aetBuilder.MoveToImmutable());

            if (json["newAnchor"] is not JObject naObj || naObj["@context"] is not null)
            {
                ErrorResponse = "Epoch recovery newAnchor must be an embedded trust anchor without '@context'!";
                return false;
            }

            if (!RoamingNetworkTrustAnchor.TryParse(naObj, out var newAnchor, out ErrorResponse) || newAnchor is null)
            {
                ErrorResponse ??= "Invalid newAnchor in epoch recovery document!";
                return false;
            }

            if (newAnchor.Id.ToString() != rnId ||
                newAnchor.URLs.Any(u => TrustListCuratorAnchor.NormalizePublicHTTPSURL(u.ToString()) is null))
            {
                ErrorResponse = "Epoch recovery newAnchor must match roamingNetworkId and declare public HTTPS URLs!";
                return false;
            }

            var canonicalNa = newAnchor.ToJSON();
            canonicalNa.Remove("@context");
            if (CanonicalJSON.Serialize(naObj) != CanonicalJSON.Serialize(canonicalNa))
            {
                ErrorResponse = "Epoch recovery newAnchor is not in canonical written form!";
                return false;
            }

            if (json["recoveryGenesis"] is not JObject genObj ||
                !RoamingNetworkCommit.TryParse(genObj, out var genesis, out ErrorResponse) || genesis is null)
            {
                ErrorResponse ??= "Invalid recoveryGenesis in epoch recovery document!";
                return false;
            }

            if (genesis.RoamingNetworkId.ToString() != rnId           ||
                genesis.Revision                    != 0              ||
                genesis.ParentIds.Length            != 0              ||
                genesis.ChangeSet                   is not null       ||
                genesis.Epoch                       != newEpoch.Number ||
                genesis.Profiles                    is null           ||
                !genesis.Profiles.Equals(newEpoch.Profiles))
            {
                ErrorResponse = "Epoch recovery recoveryGenesis must be a valid genesis commit of newEpoch!";
                return false;
            }

            if (json["newOperator"] is not JObject newOpObj ||
                !RoamingNetworkOperator.TryParse(newOpObj, out var parsedNewOp, out ErrorResponse) || parsedNewOp is null)
            {
                ErrorResponse ??= "Invalid newOperator in epoch recovery document!";
                return false;
            }

            if (parsedNewOp.KeyStatementError(newAnchor.Id) is String ksErr)
            {
                ErrorResponse = ksErr;
                return false;
            }

            if (parsedNewOp.KeyStatement is not RoamingNetworkKeyStatement newKs ||
                !RoamingNetworkTrustContext.TryCreate(newAnchor,
                                                      newKs,
                                                      newAnchor.Holders.SelectMany(keys => keys),
                                                      out _,
                                                      out ErrorResponse,
                                                      OtherIdentityKeys: parsedNewOp.IdentityKeys,
                                                      At: CheckpointEvidenceRecord.TryParseIsoTimestamp(json["signedAt"], out var parsedSignedAt) ? parsedSignedAt : Timestamp.Now))
            {
                ErrorResponse ??= "Epoch recovery newOperator keyStatement does not satisfy newAnchor quorum!";
                return false;
            }

            // newOperator is the operator of the recovery genesis, so as with every version a commit of newEpoch
            // carries, its keyStatement and the certificates of its signing keys are signed in algorithms newEpoch
            // accepts (SPECIFICATION.md 14.14, invariant 1).
            foreach (var signature in newKs.Signatures)
                if (!newEpoch.Profiles.AllowsSignatureAlgorithm(signature.Algorithm))
                {
                    ErrorResponse = $"Epoch recovery newOperator keyStatement signature algorithm '{signature.Algorithm}' is not permitted by newEpoch!";
                    return false;
                }

            foreach (var certificate in parsedNewOp.SigningKeyCertificates)
                if (!newEpoch.Profiles.AllowsSignatureAlgorithm(certificate.Algorithm))
                {
                    ErrorResponse = $"Epoch recovery newOperator certificate of the signing key '{certificate.SigningKey.Id}' algorithm '{certificate.Algorithm}' is not permitted by newEpoch!";
                    return false;
                }

            var reason = CheckpointEvidenceRecord.TextOf(json, "reason");
            if (!TrustListCuratorAnchor.IsValidPublicationId(reason, 1024))
            {
                ErrorResponse = "Epoch recovery reason must be a non-empty trimmed string!";
                return false;
            }

            if (!CheckpointEvidenceRecord.TryParseIsoTimestamp(json["signedAt"],   out var signedAt) ||
                !CheckpointEvidenceRecord.TryParseIsoTimestamp(json["validUntil"], out var validUntil) ||
                validUntil <= signedAt)
            {
                ErrorResponse = "Invalid signedAt / validUntil window on epoch recovery document!";
                return false;
            }

            var survivingBuilder = ImmutableArray.CreateBuilder<SurvivingHolderSignature>();
            if (json["survivingHolderSignatures"] is JToken shTok)
            {
                if (shTok is not JArray shArr || shArr.Count > 32)
                {
                    ErrorResponse = "Invalid survivingHolderSignatures array!";
                    return false;
                }

                var seenSh = new HashSet<String>(StringComparer.Ordinal);
                foreach (var item in shArr)
                {
                    if (item is not JObject sObj ||
                        !HistoricalMeterEvidence.Only(sObj, "A surviving holder signature", out ErrorResponse, "algorithm", "keyId", "value"))
                    {
                        ErrorResponse ??= "Invalid surviving holder signature!";
                        return false;
                    }

                    var alg = CheckpointEvidenceRecord.TextOf(sObj, "algorithm");
                    var kid = CheckpointEvidenceRecord.TextOf(sObj, "keyId");
                    var val = CheckpointEvidenceRecord.TextOf(sObj, "value");

                    if (String.IsNullOrWhiteSpace(alg) || !CheckpointEvidenceRecord.IsLowerHex(kid, 64) || String.IsNullOrWhiteSpace(val) || !seenSh.Add(kid!))
                    {
                        ErrorResponse = "Invalid or duplicate surviving holder signature!";
                        return false;
                    }
                    survivingBuilder.Add(new SurvivingHolderSignature(alg!, kid!, val!));
                }
            }

            if (json["witnessSignatures"] is not JArray wsArr || wsArr.Count is < 1 or > 32)
            {
                ErrorResponse = "Epoch recovery witnessSignatures must hold 1 to 32 entries!";
                return false;
            }

            var witnessBuilder = ImmutableArray.CreateBuilder<RecoveryWitnessSignature>(wsArr.Count);
            var seenWs         = new HashSet<String>(StringComparer.Ordinal);
            foreach (var item in wsArr)
            {
                if (item is not JObject wObj ||
                    !HistoricalMeterEvidence.Only(wObj, "A recovery witness signature", out ErrorResponse,
                                                  "witness", "algorithm", "keyId", "signedAt", "value"))
                {
                    ErrorResponse ??= "Invalid recovery witness signature!";
                    return false;
                }

                var wit = CheckpointEvidenceRecord.TextOf(wObj, "witness");
                var alg = CheckpointEvidenceRecord.TextOf(wObj, "algorithm");
                var kid = CheckpointEvidenceRecord.TextOf(wObj, "keyId");
                var val = CheckpointEvidenceRecord.TextOf(wObj, "value");

                if (!TrustListCuratorAnchor.IsValidPublicationId(wit, 512) ||
                    String.IsNullOrWhiteSpace(alg) ||
                    !CheckpointEvidenceRecord.IsLowerHex(kid, 64) ||
                    String.IsNullOrWhiteSpace(val) ||
                    !CheckpointEvidenceRecord.TryParseIsoTimestamp(wObj["signedAt"], out var wAt) ||
                    !seenWs.Add(kid!))
                {
                    ErrorResponse = "Invalid or duplicate recovery witness signature!";
                    return false;
                }

                witnessBuilder.Add(new RecoveryWitnessSignature(wit!, alg!, kid!, wAt, val!));
            }

            Recovery = new EpochRecovery(
                (JObject) json.DeepClone(),
                rnId!,
                (UInt32) abandonedEpoch,
                newEpoch,
                anchorRef,
                newAnchor,
                genesis,
                (JObject) newOpObj.DeepClone(),
                reason!,
                signedAt,
                validUntil,
                survivingBuilder.ToImmutable(),
                witnessBuilder.MoveToImmutable()
            );
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryVerify(...)

        public Boolean TryVerify(RoamingNetworkTrustAnchor                     OldAnchor,
                                 RoamingNetworkCheckpoint                      AnchorCheckpointObject,
                                 EpochRecoveryPolicy                           Policy,
                                 [NotNullWhen(true)]  out VerifiedEpochRecovery? Verified,
                                 [NotNullWhen(false)] out String?              ErrorResponse,
                                 JObject?                                      AnchorVersionJSON   = null,
                                 JObject?                                      RecoveryVersionJSON = null)
        {

            Verified      = null;
            ErrorResponse = null;

            if (OldAnchor.Id.ToString() != RoamingNetworkId)
            {
                ErrorResponse = "Epoch recovery roamingNetworkId does not match the local pre-loss trust anchor!";
                return false;
            }

            if (Policy.RequiredSurvivingHolders < 0 ||
                (Policy.RequiredSurvivingHolders == 0 && !Policy.AllowZeroSurvivingHolders))
            {
                ErrorResponse = "Zero surviving holders require explicit AllowZeroSurvivingHolders policy override!";
                return false;
            }

            if (Policy.RequiredAnchorWitnesses < 1 || Policy.RequiredRecoveryWitnesses < 1)
            {
                ErrorResponse = "Epoch recovery requires at least 1 anchor witness and 1 recovery witness!";
                return false;
            }

            if (!(SignedAt <= Policy.At && Policy.At <= ValidUntil))
            {
                ErrorResponse = "Epoch recovery ceremony is not valid at the evaluation timestamp!";
                return false;
            }

            // 1. Verify AnchorCheckpointObject matches AnchorCheckpoint and carries RequiredAnchorWitnesses independent witness signatures!
            if (AnchorCheckpointObject.RoamingNetworkId.ToString() != RoamingNetworkId              ||
                AnchorCheckpointObject.Epoch                       != AbandonedEpoch                ||
                AnchorCheckpointObject.Id.ToString()               != AnchorCheckpoint.CheckpointId ||
                AnchorCheckpointObject.Sequence                    != AnchorCheckpoint.Sequence     ||
                AnchorCheckpointObject.CommitId.ToString()         != AnchorCheckpoint.CommitId     ||
                AnchorCheckpointObject.Revision                    != AnchorCheckpoint.Revision     ||
                !AnchorCheckpointObject.ETags.SequenceEqual(AnchorCheckpoint.ETags))
            {
                ErrorResponse = "Supplied anchor checkpoint does not match epoch recovery anchorCheckpoint!";
                return false;
            }

            var anchorWitOrgs = new HashSet<String>(StringComparer.Ordinal);
            var anchorWitIds  = new HashSet<String>(StringComparer.Ordinal);
            var anchorWitKeys = new HashSet<String>(StringComparer.Ordinal);

            foreach (var sig in AnchorCheckpointObject.Signatures)
            {
                if (sig.Role != RoamingNetworkCommitSignatureRoles.Witness)
                    continue;

                if (Policy.Witnesses.FirstOrDefault(w => w.Witness == sig.Signer && w.Key.Id == sig.KeyId) is RecoveryTrustedWitness tw &&
                    tw.Key.IsValidAt(sig.SignedAt)     &&
                    tw.Key.MaySign(POIKeyUsages.Party) &&
                    !anchorWitKeys.Contains(tw.Key.Id) &&
                    AnchorCheckpointObject.VerifySignature(sig, tw.Key.Key, tw.Key.Id, out _))
                {
                    anchorWitKeys.Add(tw.Key.Id);
                    anchorWitIds. Add(tw.Witness);
                    anchorWitOrgs.Add(tw.Organization ?? $"id:{tw.Witness}");
                }
            }

            if (anchorWitOrgs.Count < Policy.RequiredAnchorWitnesses)
            {
                ErrorResponse = $"Anchor checkpoint carries {anchorWitOrgs.Count} trusted witness organization(s), requiring {Policy.RequiredAnchorWitnesses}!";
                return false;
            }

            // 2. Verify AnchorVersionJSON & RecoveryVersionJSON, both required, preserve all non-RNO infrastructure byte-for-byte!
            RoamingNetwork? anchorVersion   = null;
            RoamingNetwork? recoveryVersion = null;
            {
                if (AnchorVersionJSON is null || RecoveryVersionJSON is null)
                {
                    ErrorResponse = "Epoch recovery requires both anchorVersion and recoveryVersion!";
                    return false;
                }

                if (!RoamingNetwork.TryParse(AnchorVersionJSON,   out var anchorRn,   out ErrorResponse) ||
                    !RoamingNetwork.TryParse(RecoveryVersionJSON, out var recoveryRn, out ErrorResponse) ||
                    anchorRn is null || recoveryRn is null)
                {
                    ErrorResponse ??= "Invalid anchorVersion or recoveryVersion of the epoch recovery!";
                    return false;
                }

                anchorVersion   = anchorRn;
                recoveryVersion = recoveryRn;

                if (!anchorRn.MatchesCommitETags(AnchorCheckpoint.ETags))
                {
                    ErrorResponse = "anchorVersion does not match anchorCheckpoint ETags!";
                    return false;
                }

                if (!recoveryRn.MatchesCommitETags(RecoveryGenesis.ETags))
                {
                    ErrorResponse = "recoveryVersion does not match recoveryGenesis ETags!";
                    return false;
                }

                if (RecoveryVersionJSON["operator"] is not JObject recOpObj ||
                    CanonicalJSON.Serialize(recOpObj) != CanonicalJSON.Serialize(NewOperator))
                {
                    ErrorResponse = "RecoveryVersion operator does not match epoch recovery newOperator!";
                    return false;
                }

                var strippedAnchor   = StripRotatedOperatorFieldsAndRootLastChange(AnchorVersionJSON);
                var strippedRecovery = StripRotatedOperatorFieldsAndRootLastChange(RecoveryVersionJSON);

                if (CanonicalJSON.Serialize(strippedAnchor) != CanonicalJSON.Serialize(strippedRecovery))
                {
                    ErrorResponse = "RecoveryVersion alters non-operator network infrastructure relative to AnchorVersion!";
                    return false;
                }

            }

            // 2a. The anchor checkpoint carries the quorum of the operator of the pre-loss trust anchor: the operator
            //     carried it before the loss, independent witnesses confirmed it (SPECIFICATION.md 14.14, invariant 2).
            var anchorHolders = OperatorHoldersSigning(anchorVersion.Operator,
                                                       OldAnchor,
                                                       AnchorCheckpointObject.Signatures,
                                                       (signature, key) => AnchorCheckpointObject.VerifySignature(signature, key.Key, key.Id, out _),
                                                       null,
                                                       out _);

            if (anchorHolders!.Count < OldAnchor.MinConsensus)
            {
                ErrorResponse = $"Anchor checkpoint carries roamingNetworkOperator signatures of {anchorHolders.Count} holder(s) of the pre-loss trust anchor, requiring {OldAnchor.MinConsensus}!";
                return false;
            }

            // 2b. The recovery genesis carries the quorum of newAnchor: its holders confirm the content the new epoch
            //     starts with, not only their keys; every roamingNetworkOperator signature of it must be valid, in an
            //     algorithm newEpoch accepts (SPECIFICATION.md 14.14, invariant 3).
            var genesisHolders = OperatorHoldersSigning(recoveryVersion.Operator,
                                                        NewAnchor,
                                                        RecoveryGenesis.Signatures,
                                                        (signature, key) => RecoveryGenesis.VerifySignature(signature, key.Key, key.Id, out _),
                                                        NewEpoch.Profiles.AllowsSignatureAlgorithm,
                                                        out var genesisError);

            if (genesisHolders is null)
            {
                ErrorResponse = genesisError;
                return false;
            }

            if (genesisHolders.Count < NewAnchor.MinConsensus)
            {
                ErrorResponse = $"Recovery genesis carries roamingNetworkOperator signatures of {genesisHolders.Count} holder(s) of newAnchor, requiring {NewAnchor.MinConsensus}!";
                return false;
            }

            // 3. Verify surviving pre-loss holder signatures
            var contentWithContext = ContentJSON();
            var oldKeyMap = (Policy.OldIdentityKeys ?? []).ToDictionary(k => k.Id, StringComparer.Ordinal);
            var holderIndexByKey = new Dictionary<String, Int32>(StringComparer.Ordinal);
            for (var idx = 0; idx < OldAnchor.Holders.Count; idx++)
                foreach (var kid in OldAnchor.Holders[idx])
                    holderIndexByKey[kid] = idx;

            var signedSurvivingHolders = new HashSet<Int32>();
            foreach (var shSig in SurvivingHolderSignatures)
            {
                if (!holderIndexByKey.TryGetValue(shSig.KeyId, out var hIdx) ||
                    !oldKeyMap.TryGetValue(shSig.KeyId, out var oldKey))
                {
                    continue;
                }

                if (!oldKey.IsValidAt(SignedAt))
                {
                    ErrorResponse = $"Surviving holder identity key '{oldKey.Id}' was not valid at signedAt!";
                    return false;
                }

                // A recovery is bound by the algorithms of the epoch it leads into (SPECIFICATION.md 14.14, invariant 4).
                if (!NewEpoch.Profiles.AllowsSignatureAlgorithm(shSig.Algorithm))
                {
                    ErrorResponse = $"Surviving holder signature algorithm '{shSig.Algorithm}' is not permitted by newEpoch!";
                    return false;
                }

                var bytes = GetSurvivingHolderSigningBytes(contentWithContext, shSig.Algorithm, shSig.KeyId);
                if (!CheckpointEvidenceRecord.VerifyRawSignature(shSig.Algorithm, oldKey, bytes, shSig.Value))
                {
                    ErrorResponse = "Invalid surviving holder signature on epoch recovery!";
                    return false;
                }

                signedSurvivingHolders.Add(hIdx);
            }

            if (signedSurvivingHolders.Count < Policy.RequiredSurvivingHolders)
            {
                ErrorResponse = $"Epoch recovery carries {signedSurvivingHolders.Count} surviving holder signature(s), requiring {Policy.RequiredSurvivingHolders}!";
                return false;
            }

            // 4. Verify independent recovery witness quorum (distinct organizations!)
            var recWitOrgs = new HashSet<String>(StringComparer.Ordinal);
            var recWitIds  = new HashSet<String>(StringComparer.Ordinal);

            foreach (var wSig in WitnessSignatures)
            {
                if (wSig.SignedAt < SignedAt || wSig.SignedAt > ValidUntil)
                    continue;

                if (Policy.Witnesses.FirstOrDefault(w => w.Witness == wSig.Witness && w.Key.Id == wSig.KeyId) is not RecoveryTrustedWitness tw)
                    continue;

                if (!tw.Key.IsValidAt(wSig.SignedAt) || !tw.Key.MaySign(POIKeyUsages.Party))
                {
                    ErrorResponse = $"Recovery witness key '{tw.Key.Id}' is not valid or authorized for 'party'!";
                    return false;
                }

                if (!NewEpoch.Profiles.AllowsSignatureAlgorithm(wSig.Algorithm))
                {
                    ErrorResponse = $"Recovery witness signature algorithm '{wSig.Algorithm}' is not permitted by newEpoch!";
                    return false;
                }

                var bytes = GetWitnessSigningBytes(contentWithContext, wSig.Witness, wSig.Algorithm, wSig.KeyId, wSig.SignedAt);
                if (!CheckpointEvidenceRecord.VerifyRawSignature(wSig.Algorithm, tw.Key, bytes, wSig.Value))
                {
                    ErrorResponse = "Invalid witness signature on epoch recovery!";
                    return false;
                }

                recWitIds. Add(tw.Witness);
                recWitOrgs.Add(tw.Organization ?? $"id:{tw.Witness}");
            }

            if (recWitOrgs.Count < Policy.RequiredRecoveryWitnesses)
            {
                ErrorResponse = $"Epoch recovery is signed by {recWitOrgs.Count} trusted witness organization(s), requiring {Policy.RequiredRecoveryWitnesses}!";
                return false;
            }

            Verified = new VerifiedEpochRecovery(
                this,
                Digest,
                TrustTransition.PolicyIdOf(OldAnchor),
                TrustTransition.PolicyIdOf(NewAnchor),
                NewAnchor,
                [ .. signedSurvivingHolders.Order() ],
                [ .. recWitIds.Order(StringComparer.Ordinal) ],
                [ .. anchorWitIds.Order(StringComparer.Ordinal) ]
            );
            ErrorResponse = null;
            return true;

        }

        /// <summary>
        /// The holders of the given trust anchor whose roamingNetworkOperator signatures among the given ones count: by a
        /// signing key the given operator certifies for an identity key the anchor names, valid at its signedAt, for signing
        /// as a party, verifying, each holder once. Strict where a list of allowed algorithms is given: then every
        /// roamingNetworkOperator signature must count, and null with the reason is returned for the first one that does not.
        /// </summary>
        private static HashSet<Int32>? OperatorHoldersSigning(RoamingNetworkOperator?                                    Operator,
                                                              RoamingNetworkTrustAnchor                                  Anchor,
                                                              IEnumerable<RoamingNetworkCommitSignature>                Signatures,
                                                              Func<RoamingNetworkCommitSignature, POIPublicKey, Boolean>  Verifies,
                                                              Func<String, Boolean>?                                     Allowed,
                                                              out String?                                                ErrorResponse)
        {

            ErrorResponse = null;

            var holderIndexByKey = new Dictionary<String, Int32>(StringComparer.Ordinal);
            for (var index = 0; index < Anchor.Holders.Count; index++)
                foreach (var keyId in Anchor.Holders[index])
                    holderIndexByKey[keyId] = index;

            var holders = new HashSet<Int32>();

            foreach (var signature in Signatures)
            {

                if (signature.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                    continue;

                String? why = null;

                if (Operator?.SigningKeyCertificates.FirstOrDefault(certificate => certificate.SigningKey.Id == signature.KeyId) is not RoamingNetworkSigningKeyCertificate certificate)
                    why = $"its key '{signature.KeyId}' is not certified by the operator";

                else if (!certificate.TryVerify(Operator.IdentityKeys, out var identityKey, out var certificateError, Anchor.Keys))
                    why = certificateError;

                else if (!holderIndexByKey.TryGetValue(identityKey.Id, out var holder))
                    why = $"the identity key '{identityKey.Id}' is not one of the trust anchor";

                else if (!certificate.SigningKey.MaySign(POIKeyUsages.Party) || !certificate.SigningKey.IsValidAt(signature.SignedAt))
                    why = $"its key '{signature.KeyId}' is not valid at its signedAt or not for signing as a party";

                else if (Allowed is not null && !Allowed(signature.Algorithm))
                    why = $"its algorithm '{signature.Algorithm}' is not permitted by newEpoch";

                else if (!Verifies(signature, certificate.SigningKey))
                    why = "it does not verify";

                else
                    holders.Add(holder);

                if (why is not null && Allowed is not null)
                {
                    ErrorResponse = $"Invalid roamingNetworkOperator signature of the recovery genesis by '{signature.KeyId}': {why}!";
                    return null;
                }

            }

            return holders;

        }

        private static JObject StripRotatedOperatorFieldsAndRootLastChange(JObject NetworkJSON)
        {
            var copy = (JObject) NetworkJSON.DeepClone();
            copy.Remove("@context");
            copy.Remove("eTags");
            copy.Remove("revision");
            copy.Remove("lastChange");

            // Of the operator only what a recovery rotates (SPECIFICATION.md, section 14.14, rule 3): its name, its
            // creation and all else it names stay as they were.
            if (copy["operator"] is JObject networkOperator)
            {
                networkOperator.Remove("identityKeys");
                networkOperator.Remove("keyStatement");
                networkOperator.Remove("signingKeyCertificates");
                networkOperator.Remove("minConsensus");
                networkOperator.Remove("lastChange");
            }

            return copy;
        }

        #endregion

    }

}

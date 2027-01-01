/*
 * Copyright (c) 2014-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Exact SHA-256 bindings of the commercial objects a customer consents to before charging starts
    /// (SPECIFICATION.md, section 14.9; WWCP_POI.TS customerConsentHashes).
    /// </summary>
    /// <param name="TariffSHA256">The SHA-256 of the canonical JSON of the complete ChargingTariff, if any.</param>
    /// <param name="PriceStatementDigest">The chain digest of the PriceStatement (without value), if any.</param>
    /// <param name="PriceStatementSHA256">The SHA-256 of the canonical JSON of the complete signed PriceStatement (with value), if any.</param>
    /// <param name="OfferSHA256">The SHA-256 of the canonical JSON of the complete ChargingTariffOffer, if any.</param>
    public sealed record CustomerConsentHashes(String?  TariffSHA256           = null,
                                               String?  PriceStatementDigest   = null,
                                               String?  PriceStatementSHA256   = null,
                                               String?  OfferSHA256            = null);


    /// <summary>
    /// Optional local caller pins for verifying a customer consent receipt from the perspective of the driver's own app
    /// or wallet (SPECIFICATION.md, section 14.9; WWCP_POI.TS CustomerConsentPolicy). Never read from untrusted session
    /// evidence.
    /// </summary>
    /// <param name="ExpectedEphemeralKeyThumbprint">The 64-hex SHA-256 COSE Key Thumbprint of the driver's ephemeral session key, if pinned locally.</param>
    /// <param name="ExpectedReceiptSHA256">The 64-hex SHA-256 digest of the complete countersigned receipt, if pinned locally.</param>
    public sealed partial record CustomerConsentPolicy(String?  ExpectedEphemeralKeyThumbprint   = null,
                                                       String?  ExpectedReceiptSHA256            = null)
    {

        [GeneratedRegex(@"^[0-9a-f]{64}\z")]
        private static partial Regex SHA256Hex();

        /// <summary>
        /// Whether this policy pins at least one driver-held expectation.
        /// </summary>
        public Boolean IsPinned
            => ExpectedEphemeralKeyThumbprint is not null || ExpectedReceiptSHA256 is not null;

        /// <summary>
        /// Whether all supplied expectations are valid 64-character lowercase hexadecimal SHA-256 digests.
        /// </summary>
        public Boolean IsValid()
            => (ExpectedEphemeralKeyThumbprint is null || SHA256Hex().IsMatch(ExpectedEphemeralKeyThumbprint)) &&
               (ExpectedReceiptSHA256          is null || SHA256Hex().IsMatch(ExpectedReceiptSHA256));

        /// <summary>
        /// Try to parse a local customer consent policy JSON object.
        /// </summary>
        public static Boolean TryParse(JToken?                                       JSON,
                                       [NotNullWhen(true)]  out CustomerConsentPolicy?  Policy,
                                       [NotNullWhen(false)] out String?                 ErrorResponse)
        {

            Policy = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "Customer consent policy must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "Customer consent policy", out ErrorResponse,
                                              "expectedEphemeralKeyThumbprint", "expectedReceiptSHA256"))
            {
                return false;
            }

            String? thumbprint = null;
            if (json["expectedEphemeralKeyThumbprint"] is JToken thumbToken)
            {
                if (thumbToken.Type != JTokenType.String || !SHA256Hex().IsMatch(thumbToken.Value<String>()!))
                {
                    ErrorResponse = "Invalid customer consent evaluation context!";
                    return false;
                }
                thumbprint = thumbToken.Value<String>()!;
            }

            String? receiptHash = null;
            if (json["expectedReceiptSHA256"] is JToken receiptToken)
            {
                if (receiptToken.Type != JTokenType.String || !SHA256Hex().IsMatch(receiptToken.Value<String>()!))
                {
                    ErrorResponse = "Invalid customer consent evaluation context!";
                    return false;
                }
                receiptHash = receiptToken.Value<String>()!;
            }

            Policy         = new CustomerConsentPolicy(thumbprint, receiptHash);
            ErrorResponse  = null;
            return true;

        }

    }


    /// <summary>
    /// A privacy-preserving pre-session customer consent intent signed by a single-session ephemeral COSE keypair
    /// generated by the driver's app (SPECIFICATION.md, section 14.9, customerConsent/v1; WWCP_POI.TS CustomerConsent).
    /// Carries no persistent customer identity, contract ID, or key holder metadata.
    /// </summary>
    public sealed partial class CustomerConsent
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/customerConsent/v1";

        /// <summary>
        /// Maximum validity window of a pre-session customer consent intent (15 minutes).
        /// </summary>
        public static readonly TimeSpan MaxValidityWindow = TimeSpan.FromMinutes(15);

        private static readonly String[] Properties = [
            "@context", "roamingNetworkId", "EVSEId", "chargingMode",
            "chargingTariffId", "tariffSHA256",
            "priceStatementDigest", "priceStatementSHA256",
            "chargingTariffOfferId", "offerSHA256",
            "eMobilityProviderId", "nonce", "ephemeralKey",
            "consentedAt", "notAfter", "algorithm", "value"
        ];

        [GeneratedRegex(@"^[0-9a-f]{64}\z")]
        internal static partial Regex SHA256Hex();

        [GeneratedRegex(@"^(?:[0-9a-f]{2}){16,64}\z")]
        private static partial Regex NonceHex();

        [GeneratedRegex(@"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})\.(\d{3})Z\z")]
        internal static partial Regex StrictTimestamp();

        #endregion

        #region Properties

        /// <summary>
        /// The JSON as signed.
        /// </summary>
        public JObject         JSON                     { get; }

        /// <summary>
        /// The roaming network identification.
        /// </summary>
        public String          RoamingNetworkId         => Text("roamingNetworkId");

        /// <summary>
        /// The EVSE identification.
        /// </summary>
        public String          EVSEId                   => Text("EVSEId");

        /// <summary>
        /// The charging mode: "adhoc" or "contract".
        /// </summary>
        public String          ChargingMode             => Text("chargingMode");

        /// <summary>
        /// The base charging tariff identification, when bound.
        /// </summary>
        public String?         ChargingTariffId         => OptionalText("chargingTariffId");

        /// <summary>
        /// The SHA-256 of the canonical JSON of the complete ChargingTariff, when bound.
        /// </summary>
        public String?         TariffSHA256             => OptionalText("tariffSHA256");

        /// <summary>
        /// The chain digest of the selected PriceStatement (without value), when bound.
        /// </summary>
        public String?         PriceStatementDigest     => OptionalText("priceStatementDigest");

        /// <summary>
        /// The SHA-256 of the canonical JSON of the complete signed PriceStatement (with value), when bound.
        /// </summary>
        public String?         PriceStatementSHA256     => OptionalText("priceStatementSHA256");

        /// <summary>
        /// The charging tariff offer identification, when bound.
        /// </summary>
        public String?         ChargingTariffOfferId    => OptionalText("chargingTariffOfferId");

        /// <summary>
        /// The SHA-256 of the canonical JSON of the complete ChargingTariffOffer, when bound.
        /// </summary>
        public String?         OfferSHA256              => OptionalText("offerSHA256");

        /// <summary>
        /// The e-mobility provider identification for contract roaming sessions, when bound.
        /// </summary>
        public String?         EMobilityProviderId      => OptionalText("eMobilityProviderId");

        /// <summary>
        /// The per-session random nonce (16 to 64 bytes as lowercase hex).
        /// </summary>
        public String          Nonce                    => Text("nonce");

        /// <summary>
        /// The single-session ephemeral public COSE key of the driver's app.
        /// </summary>
        public POIPublicKey    EphemeralKey             { get; }

        /// <summary>
        /// When the driver consented.
        /// </summary>
        public DateTimeOffset  ConsentedAt              { get; }

        /// <summary>
        /// When this pre-session consent expires (at most 15 minutes after ConsentedAt).
        /// </summary>
        public DateTimeOffset  NotAfter                 { get; }

        /// <summary>
        /// The COSE signature algorithm name.
        /// </summary>
        public String          Algorithm                => Text("algorithm");

        /// <summary>
        /// The customer's ephemeral signature in canonical Base64.
        /// </summary>
        public String          Value                    => Text("value");

        #endregion

        #region (private) Constructor(s)

        private CustomerConsent(JObject         JSON,
                                POIPublicKey    EphemeralKey,
                                DateTimeOffset  ConsentedAt,
                                DateTimeOffset  NotAfter)
        {

            this.JSON          = JSON;
            this.EphemeralKey  = EphemeralKey;
            this.ConsentedAt   = ConsentedAt;
            this.NotAfter      = NotAfter;

        }

        #endregion


        #region (static) HashesOf(Tariff = null, PriceStatement = null, Offer = null)

        /// <summary>
        /// Compute the canonical SHA-256 hashes bound by a customer consent intent (SPECIFICATION.md, section 14.9).
        /// </summary>
        public static CustomerConsentHashes HashesOf(JObject?  Tariff           = null,
                                                     JObject?  PriceStatement   = null,
                                                     JObject?  Offer            = null)
        {

            String? statementDigest = null;
            String? statementSHA256 = null;

            if (PriceStatement is not null)
            {
                if (!RoamingNetworkPriceStatement.TryParse(PriceStatement, out var parsed, out var error))
                    throw new ArgumentException(error, nameof(PriceStatement));

                statementDigest = parsed.Digest;
                statementSHA256 = Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(PriceStatement)));
            }

            return new CustomerConsentHashes(
                TariffSHA256:          Tariff is null ? null : Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(Tariff))),
                PriceStatementDigest:  statementDigest,
                PriceStatementSHA256:  statementSHA256,
                OfferSHA256:           Offer  is null ? null : Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(Offer))));

        }

        #endregion

        #region (static) Create(EphemeralPrivateKey, Algorithm, RoamingNetworkId, EVSEId, Nonce, ConsentedAt, NotAfter, …)

        /// <summary>
        /// Create and sign a privacy-preserving pre-session customer consent intent using a fresh ephemeral private key.
        /// </summary>
        public static CustomerConsent Create(AsymmetricKeyParameter  EphemeralPrivateKey,
                                             COSEAlgorithm           Algorithm,
                                             RoamingNetwork_Id       RoamingNetworkId,
                                             String                  EVSEId,
                                             String                  Nonce,
                                             DateTimeOffset          ConsentedAt,
                                             DateTimeOffset          NotAfter,
                                             String                  ChargingMode          = SessionPriceAgreement.AdHoc,
                                             JObject?                Tariff                = null,
                                             JObject?                PriceStatement        = null,
                                             JObject?                Offer                 = null,
                                             String?                 EMobilityProviderId   = null,
                                             Boolean                 Deterministic         = true)
        {

            if (!EphemeralPrivateKey.IsPrivate)
                throw new ArgumentException("Signing requires a private asymmetric key!", nameof(EphemeralPrivateKey));

            var ephemeralPub = POIPublicKey.From(EphemeralPrivateKey);
            var hashes       = HashesOf(Tariff, PriceStatement, Offer);

            var json = new JObject(
                new JProperty("@context",          JSONLDContext),
                new JProperty("roamingNetworkId",  RoamingNetworkId.ToString()),
                new JProperty("EVSEId",            EVSEId),
                new JProperty("chargingMode",      ChargingMode));

            if (Tariff is not null)
            {
                json.Add("chargingTariffId", VerifiedChargingStation.IdOf(Tariff));
                json.Add("tariffSHA256",     hashes.TariffSHA256);
            }

            if (PriceStatement is not null)
            {
                json.Add("priceStatementDigest", hashes.PriceStatementDigest);
                json.Add("priceStatementSHA256", hashes.PriceStatementSHA256);
            }

            if (Offer is not null)
            {
                json.Add("chargingTariffOfferId", VerifiedChargingStation.IdOf(Offer));
                json.Add("offerSHA256",           hashes.OfferSHA256);
            }

            if (EMobilityProviderId is not null)
                json.Add("eMobilityProviderId", EMobilityProviderId);

            json.Add("nonce",        Nonce);
            json.Add("ephemeralKey", new JObject(new JProperty("@id", ephemeralPub.Id),
                                                 new JProperty("key", Convert.ToBase64String(ephemeralPub.Key.ToByteArray(CBORWriterOptions.Canonical)))));
            json.Add("consentedAt",  ConsentedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            json.Add("notAfter",     NotAfter.   ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            json.Add("algorithm",    Algorithm.Name);

            json.Add("value", Convert.ToBase64String(Algorithm.Sign(CanonicalJSON.ToUTF8Bytes(json), EphemeralPrivateKey, Deterministic: Deterministic)));

            return TryParse(json, out var consent, out var error)
                       ? consent
                       : throw new ArgumentException(error);

        }

        #endregion

        #region (static) TryParse(JSON, out Consent, out ErrorResponse)

        /// <summary>
        /// Try to read a customer consent intent, naming nothing else.
        /// </summary>
        public static Boolean TryParse(JToken?                                     JSON,
                                       [NotNullWhen(true)]  out CustomerConsent?   Consent,
                                       [NotNullWhen(false)] out String?            ErrorResponse)
        {

            Consent = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "Customer consent must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "Customer consent", out ErrorResponse, Properties))
                return false;

            if (json["@context"]?.Type != JTokenType.String || json["@context"]!.Value<String>() != JSONLDContext)
            {
                ErrorResponse = "Unsupported customer consent context!";
                return false;
            }

            foreach (var requiredId in new[] { "roamingNetworkId", "EVSEId", "algorithm" })
                if (!TryGetIdentifier(json, requiredId, "Invalid customer consent identity!", out _, out ErrorResponse))
                    return false;

            if (json["chargingMode"]?.Type != JTokenType.String ||
                json["chargingMode"]!.Value<String>() is not (SessionPriceAgreement.AdHoc or SessionPriceAgreement.Contract))
            {
                ErrorResponse = "Customer consent chargingMode must be 'adhoc' or 'contract'!";
                return false;
            }

            var chargingMode = json["chargingMode"]!.Value<String>()!;

            if (json["eMobilityProviderId"] is not null)
            {
                if (!TryGetIdentifier(json, "eMobilityProviderId", "Invalid customer consent identity!", out _, out ErrorResponse))
                    return false;

                if (chargingMode == SessionPriceAgreement.AdHoc)
                {
                    ErrorResponse = "Ad-hoc customer consent must not name an e-mobility provider!";
                    return false;
                }
            }

            var hasTariffId   = json["chargingTariffId"]      is not null;
            var hasTariffHash = json["tariffSHA256"]          is not null;
            var hasStmtDigest = json["priceStatementDigest"]  is not null;
            var hasStmtHash   = json["priceStatementSHA256"]  is not null;
            var hasOfferId    = json["chargingTariffOfferId"] is not null;
            var hasOfferHash  = json["offerSHA256"]           is not null;

            if (hasTariffId != hasTariffHash ||
                hasStmtDigest != hasStmtHash ||
                (hasStmtDigest && !hasTariffId) ||
                hasOfferId != hasOfferHash ||
                (!hasTariffHash && !hasOfferHash))
            {
                ErrorResponse = "Invalid customer consent commercial bindings!";
                return false;
            }

            if (hasTariffId)
            {
                if (!TryGetIdentifier(json, "chargingTariffId", "Invalid customer consent identity!", out _, out ErrorResponse))
                    return false;

                if (json["tariffSHA256"]?.Type != JTokenType.String || !SHA256Hex().IsMatch(json["tariffSHA256"]!.Value<String>()!))
                {
                    ErrorResponse = "Invalid customer consent commercial bindings!";
                    return false;
                }
            }

            if (hasStmtDigest &&
                (json["priceStatementDigest"]?.Type != JTokenType.String || !SHA256Hex().IsMatch(json["priceStatementDigest"]!.Value<String>()!) ||
                 json["priceStatementSHA256"]?.Type != JTokenType.String || !SHA256Hex().IsMatch(json["priceStatementSHA256"]!.Value<String>()!)))
            {
                ErrorResponse = "Invalid customer consent commercial bindings!";
                return false;
            }

            if (hasOfferId)
            {
                if (!TryGetIdentifier(json, "chargingTariffOfferId", "Invalid customer consent identity!", out _, out ErrorResponse))
                    return false;

                if (json["offerSHA256"]?.Type != JTokenType.String || !SHA256Hex().IsMatch(json["offerSHA256"]!.Value<String>()!))
                {
                    ErrorResponse = "Invalid customer consent commercial bindings!";
                    return false;
                }
            }

            if (json["nonce"]?.Type != JTokenType.String || !NonceHex().IsMatch(json["nonce"]!.Value<String>()!))
            {
                ErrorResponse = "Customer consent nonce must be 16 to 64 bytes of lowercase hex!";
                return false;
            }

            if (json["ephemeralKey"] is not JObject ephObj ||
                !HistoricalMeterEvidence.Only(ephObj, "An ephemeral customer consent key", out _, "@id", "key") ||
                !POIPublicKey.TryParse(ephObj, out var ephemeralKey, out _))
            {
                ErrorResponse = "Invalid ephemeral customer consent key!";
                return false;
            }

            if (!TryStrictTimestamp(json, "consentedAt", out var consentedAt, out ErrorResponse) ||
                !TryStrictTimestamp(json, "notAfter",    out var notAfter,    out ErrorResponse))
            {
                return false;
            }

            if (notAfter <= consentedAt || notAfter - consentedAt > MaxValidityWindow)
            {
                ErrorResponse = "Customer consent validity window must be positive and at most 15 minutes!";
                return false;
            }

            if (json["value"]?.Type != JTokenType.String || json["value"]!.Value<String>()!.Length is 0 or > 131072)
            {
                ErrorResponse = "Invalid customer consent signature size!";
                return false;
            }

            Consent        = new CustomerConsent(json, ephemeralKey, consentedAt, notAfter);
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region GetSigningBytes() / TryVerifySignature(out ErrorResponse)

        /// <summary>
        /// The signature input: canonical JSON of the consent intent without its value.
        /// </summary>
        public Byte[] GetSigningBytes()
        {
            var signed = (JObject) JSON.DeepClone();
            signed.Remove("value");
            return CanonicalJSON.ToUTF8Bytes(signed);
        }

        /// <summary>
        /// Verify the customer's ephemeral signature on this consent intent.
        /// </summary>
        public Boolean TryVerifySignature([NotNullWhen(false)] out String? ErrorResponse)
        {

            if (!VerifiedTrustTransition.TryVerifySignature(Algorithm, EphemeralKey, GetSigningBytes(), Value, out _))
            {
                ErrorResponse = "Invalid ephemeral customer consent signature!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion


        #region (internal) Helpers

        private String Text(String Name)
            => JSON[Name]!.Value<String>()!;

        private String? OptionalText(String Name)
            => JSON[Name]?.Value<String>();

        internal static Boolean TryGetIdentifier(JObject                           JSON,
                                                 String                            Property,
                                                 String                            InvalidMessage,
                                                 [NotNullWhen(true)]  out String?  Identifier,
                                                 [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Identifier = null;

            if (JSON[Property]?.Type != JTokenType.String)
            {
                ErrorResponse = InvalidMessage;
                return false;
            }

            var text = JSON[Property]!.Value<String>()!;

            if (!TrustListCuratorAnchor.IsValidPublicationId(text, 512))
            {
                ErrorResponse = InvalidMessage;
                return false;
            }

            Identifier     = text;
            ErrorResponse  = null;
            return true;

        }

        internal static Boolean TryStrictTimestamp(JObject                           JSON,
                                                   String                            Property,
                                                   out DateTimeOffset                Timestamp,
                                                   [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Timestamp = default;

            if (JSON[Property]?.Type != JTokenType.String)
            {
                ErrorResponse = $"The property '{Property}' must be a text!";
                return false;
            }

            var text = JSON[Property]!.Value<String>()!;

            if (!StrictTimestamp().IsMatch(text) ||
                text.StartsWith("0000-", StringComparison.Ordinal) ||
                !DateTimeOffset.TryParseExact(text,
                                              "yyyy-MM-ddTHH:mm:ss.fffZ",
                                              CultureInfo.InvariantCulture,
                                              DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                              out Timestamp) ||
                Timestamp.ToISO8601() != text)
            {
                ErrorResponse = $"'{text}' is no UTC millisecond timestamp ('yyyy-MM-ddTHH:mm:ss.fffZ')!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

    }


    /// <summary>
    /// A bilateral pre-session customer consent receipt countersigned before charging starts by the charging station
    /// operator or e-mobility provider (SPECIFICATION.md, section 14.9, customerConsentReceipt/v1; WWCP_POI.TS
    /// CustomerConsentReceipt).
    /// </summary>
    public sealed class CustomerConsentReceipt
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext               = "https://open.charging.cloud/contexts/wwcp/customerConsentReceipt/v1";

        /// <summary>
        /// Counterparty role of a charging station operator.
        /// </summary>
        public const String ChargingStationOperatorRole = RoamingNetworkCommitSignatureRoles.ChargingStationOperator;

        /// <summary>
        /// Counterparty role of an e-mobility provider.
        /// </summary>
        public const String EMobilityProviderRole       = "eMobilityProvider";

        private static readonly String[] Properties = [
            "@context", "consent", "role", "signer", "countersignedAt", "algorithm", "keyId", "value"
        ];

        #endregion

        #region Properties

        /// <summary>
        /// The JSON as signed.
        /// </summary>
        public JObject          JSON               { get; }

        /// <summary>
        /// The embedded customer consent intent signed by the customer's ephemeral key.
        /// </summary>
        public CustomerConsent  Consent            { get; }

        /// <summary>
        /// The counterparty role: "chargingStationOperator" or "eMobilityProvider".
        /// </summary>
        public String           Role               => Text("role");

        /// <summary>
        /// The counterparty identification.
        /// </summary>
        public String           Signer             => Text("signer");

        /// <summary>
        /// When the counterparty countersigned the receipt.
        /// </summary>
        public DateTimeOffset   CountersignedAt    { get; }

        /// <summary>
        /// The counterparty COSE signature algorithm name.
        /// </summary>
        public String           Algorithm          => Text("algorithm");

        /// <summary>
        /// The @id of the counterparty signing key.
        /// </summary>
        public String           KeyId              => Text("keyId");

        /// <summary>
        /// The counterparty signature in canonical Base64.
        /// </summary>
        public String           Value              => Text("value");

        #endregion

        #region (private) Constructor(s)

        private CustomerConsentReceipt(JObject          JSON,
                                       CustomerConsent  Consent,
                                       DateTimeOffset   CountersignedAt)
        {

            this.JSON             = JSON;
            this.Consent          = Consent;
            this.CountersignedAt  = CountersignedAt;

        }

        #endregion


        #region (static) Create(CounterpartyPrivateKey, KeyId, Algorithm, Consent, Role, Signer, CountersignedAt, Deterministic = true)

        /// <summary>
        /// Countersign a verified customer consent intent as the charging station operator or e-mobility provider.
        /// </summary>
        public static CustomerConsentReceipt Create(AsymmetricKeyParameter  CounterpartyPrivateKey,
                                                    String                  KeyId,
                                                    COSEAlgorithm           Algorithm,
                                                    CustomerConsent         Consent,
                                                    String                  Role,
                                                    String                  Signer,
                                                    DateTimeOffset          CountersignedAt,
                                                    Boolean                 Deterministic   = true)
        {

            if (!CounterpartyPrivateKey.IsPrivate)
                throw new ArgumentException("Signing requires a private asymmetric key!", nameof(CounterpartyPrivateKey));

            if (!Consent.TryVerifySignature(out var consentError))
                throw new ArgumentException(consentError, nameof(Consent));

            var json = new JObject(
                new JProperty("@context",         JSONLDContext),
                new JProperty("consent",          Consent.JSON.DeepClone()),
                new JProperty("role",             Role),
                new JProperty("signer",           Signer),
                new JProperty("countersignedAt",  CountersignedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
                new JProperty("algorithm",        Algorithm.Name),
                new JProperty("keyId",            KeyId));

            json.Add("value", Convert.ToBase64String(Algorithm.Sign(CanonicalJSON.ToUTF8Bytes(json), CounterpartyPrivateKey, Deterministic: Deterministic)));

            return TryParse(json, out var receipt, out var error)
                       ? receipt
                       : throw new ArgumentException(error);

        }

        #endregion

        #region (static) TryParse(JSON, out Receipt, out ErrorResponse)

        /// <summary>
        /// Try to read a customer consent receipt, naming nothing else.
        /// </summary>
        public static Boolean TryParse(JToken?                                            JSON,
                                       [NotNullWhen(true)]  out CustomerConsentReceipt?   Receipt,
                                       [NotNullWhen(false)] out String?                   ErrorResponse)
        {

            Receipt = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "Customer consent receipt must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "Customer consent receipt", out ErrorResponse, Properties))
                return false;

            if (json["@context"]?.Type != JTokenType.String || json["@context"]!.Value<String>() != JSONLDContext)
            {
                ErrorResponse = "Unsupported customer consent receipt context!";
                return false;
            }

            if (!CustomerConsent.TryParse(json["consent"], out var consent, out ErrorResponse))
                return false;

            if (json["role"]?.Type != JTokenType.String ||
                json["role"]!.Value<String>() is not (ChargingStationOperatorRole or EMobilityProviderRole))
            {
                ErrorResponse = "Unsupported customer consent receipt role!";
                return false;
            }

            var role = json["role"]!.Value<String>()!;

            foreach (var field in new[] { "signer", "algorithm", "keyId" })
                if (!CustomerConsent.TryGetIdentifier(json, field, "Invalid customer consent receipt identity!", out _, out ErrorResponse))
                    return false;

            var signer = json["signer"]!.Value<String>()!;

            if (role == EMobilityProviderRole &&
                (consent.ChargingMode != SessionPriceAgreement.Contract || consent.EMobilityProviderId != signer))
            {
                ErrorResponse = "Provider-countersigned consent receipt requires contract mode naming that provider!";
                return false;
            }

            if (!CustomerConsent.TryStrictTimestamp(json, "countersignedAt", out var countersignedAt, out ErrorResponse))
                return false;

            if (countersignedAt < consent.ConsentedAt || countersignedAt > consent.NotAfter)
            {
                ErrorResponse = "Customer consent receipt must be countersigned within the consent validity window!";
                return false;
            }

            if (json["value"]?.Type != JTokenType.String || json["value"]!.Value<String>()!.Length is 0 or > 131072)
            {
                ErrorResponse = "Invalid customer consent countersignature size!";
                return false;
            }

            Receipt        = new CustomerConsentReceipt(json, consent, countersignedAt);
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region GetSigningBytes() / Digest()

        /// <summary>
        /// The counterparty signature input: canonical JSON of the receipt without its top-level value.
        /// </summary>
        public Byte[] GetSigningBytes()
        {
            var signed = (JObject) JSON.DeepClone();
            signed.Remove("value");
            return CanonicalJSON.ToUTF8Bytes(signed);
        }

        /// <summary>
        /// The SHA-256 of the canonical JSON of the complete receipt (top-level value included), as 64 lowercase hex digits.
        /// </summary>
        public String Digest()
            => Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(JSON)));

        #endregion


        private String Text(String Name)
            => JSON[Name]!.Value<String>()!;

    }


    /// <summary>
    /// What verification of a customer consent receipt established (SPECIFICATION.md, section 14.9; WWCP_POI.TS
    /// CustomerConsentVerification).
    /// </summary>
    /// <param name="Status">"bilateral-receipt-verified", "driver-pinned-receipt-verified", "not-proven" or "invalid".</param>
    /// <param name="Detail">Human-readable verification detail or failure reason.</param>
    /// <param name="DriverOrigin">"caller-pinned" when verified against a local CustomerConsentPolicy, "unpinned" otherwise.</param>
    /// <param name="Role">The verified counterparty role, if verified.</param>
    /// <param name="Signer">The verified counterparty identification, if verified.</param>
    /// <param name="KeyId">The verified counterparty signing key @id, if verified.</param>
    /// <param name="EphemeralKeyThumbprint">The 64-hex COSE thumbprint of the customer's ephemeral key, if parsed.</param>
    /// <param name="ReceiptDigest">The 64-hex SHA-256 digest of the complete receipt, if verified.</param>
    /// <param name="ConsentedAt">When the customer consented, if parsed.</param>
    /// <param name="CountersignedAt">When the counterparty countersigned, if parsed.</param>
    public sealed record CustomerConsentVerification(String           Status,
                                                     String           Detail,
                                                     String           DriverOrigin             = "unpinned",
                                                     String?          Role                     = null,
                                                     String?          Signer                   = null,
                                                     String?          KeyId                    = null,
                                                     String?          EphemeralKeyThumbprint   = null,
                                                     String?          ReceiptDigest            = null,
                                                     DateTimeOffset?  ConsentedAt              = null,
                                                     DateTimeOffset?  CountersignedAt          = null)
    {

        /// <summary>
        /// Epistemic scope of the customer key: ephemeral and unlinked across sessions.
        /// </summary>
        public String CustomerIdentity { get; } = "ephemeral-unlinked";


        #region (static) TryVerify(Receipt, Station, EVSEId, ChargingStarted, Now, out Verification, out ErrorResponse, …)

        /// <summary>
        /// Verify a customer consent receipt against a verified charging station and the session's selected commercial terms
        /// (SPECIFICATION.md, section 14.9; WWCP_POI.TS verifyCustomerConsentReceipt).
        /// </summary>
        public static Boolean TryVerify(JToken?                                               Receipt,
                                        VerifiedChargingStation                               Station,
                                        String                                                EVSEId,
                                        DateTimeOffset                                        ChargingStarted,
                                        DateTimeOffset                                        Now,
                                        [NotNullWhen(true)]  out CustomerConsentVerification? Verification,
                                        [NotNullWhen(false)] out String?                      ErrorResponse,
                                        String?                                               ChargingMode          = null,
                                        JObject?                                              Tariff                = null,
                                        JObject?                                              PriceStatement        = null,
                                        JObject?                                              Offer                 = null,
                                        String?                                               ProviderId            = null,
                                        JObject?                                              Provider              = null,
                                        IEnumerable<POIPublicKey>?                            ProviderSigningKeys   = null,
                                        IEnumerable<String>?                                  ExcludedKeyMaterial   = null,
                                        HistoricalPolicy?                                     HistoricalPolicy      = null,
                                        CustomerConsentPolicy?                                Policy                = null)
        {

            Verification = null;

            if (ChargingStarted > Now || (Policy is not null && !Policy.IsValid()))
            {
                ErrorResponse = "Invalid customer consent evaluation context!";
                return false;
            }

            CustomerConsentHashes expectedHashes;
            try
            {
                expectedHashes = CustomerConsent.HashesOf(Tariff, PriceStatement, Offer);
            }
            catch
            {
                ErrorResponse = "Invalid customer consent evaluation context!";
                return false;
            }

            if (!POIPartyKeys.TryParse(Station.Operator, out _, out var cpoIdentityKeys, out ErrorResponse))
                return false;

            ImmutableArray<POIPublicKey> parsedProvSigning  = [];
            ImmutableArray<POIPublicKey> parsedProvIdentity = [];

            if (Provider is not null)
            {

                if (!POIPartyKeys.TryParse(Provider, out parsedProvSigning, out parsedProvIdentity, out ErrorResponse))
                    return false;

                // Its keys are refused for what those of a provider in the content of a roaming network are (4.1).
                try
                {
                    (parsedProvSigning, parsedProvIdentity) = POIPartyKeys.Check(parsedProvSigning,
                                                                                 parsedProvIdentity,
                                                                                 $"the e-mobility provider '{VerifiedChargingStation.IdOf(Provider)}'");
                }
                catch (ArgumentException e)
                {
                    ErrorResponse = e.Message;
                    return false;
                }

            }

            ErrorResponse = null;

            if (Receipt is null)
            {
                Verification = new CustomerConsentVerification("not-proven", "No customer consent receipt supplied");
                return true;
            }

            if (!CustomerConsentReceipt.TryParse(Receipt, out var receipt, out var parseError))
            {
                Verification = new CustomerConsentVerification("invalid", parseError);
                return true;
            }

            var consent       = receipt.Consent;
            var providerKeys  = ProviderSigningKeys is not null
                                    ? ProviderSigningKeys.ToArray()
                                    : [.. parsedProvSigning];
            var providerId    = ProviderId ?? (Provider is null ? null : VerifiedChargingStation.IdOf(Provider));
            var excluded      = new HashSet<String>(ExcludedKeyMaterial ?? [], StringComparer.Ordinal);

            foreach (var key in Station.OperatorSigningKeys.Concat(cpoIdentityKeys).Concat(providerKeys).Concat(parsedProvIdentity))
                excluded.Add(Convert.ToHexStringLower(key.Key.Thumbprint()));

            CustomerConsentVerification Invalid(String Reason)
                => new ("invalid",
                        Reason,
                        EphemeralKeyThumbprint: consent.EphemeralKey.Id,
                        ConsentedAt:            consent.ConsentedAt,
                        CountersignedAt:        receipt.CountersignedAt);

            if (excluded.Contains(consent.EphemeralKey.Id))
            {
                Verification = Invalid("An RNO, CPO or EMSP key cannot serve as an ephemeral customer consent key!");
                return true;
            }

            if (!consent.TryVerifySignature(out var customerSigError))
            {
                Verification = Invalid(customerSigError);
                return true;
            }

            if (consent.RoamingNetworkId != Station.RoamingNetworkId.ToString() ||
                consent.EVSEId           != EVSEId                              ||
                receipt.CountersignedAt  >  ChargingStarted                     ||
                ChargingStarted          >  consent.NotAfter                    ||
                receipt.CountersignedAt  >  Now)
            {
                Verification = Invalid("Customer consent receipt does not cover this EVSE, network or session start time!");
                return true;
            }

            POIPublicKey? signerKey;

            if (receipt.Role == RoamingNetworkCommitSignatureRoles.ChargingStationOperator)
            {
                if (receipt.Signer != VerifiedChargingStation.IdOf(Station.Operator))
                {
                    Verification = Invalid("Unauthorized, expired or compromised consent receipt countersigner!");
                    return true;
                }
                signerKey = Station.OperatorSigningKeys.FirstOrDefault(item => item.Id == receipt.KeyId);
            }
            else
            {
                if (providerId is null || receipt.Signer != providerId)
                {
                    Verification = Invalid("Unauthorized, expired or compromised consent receipt countersigner!");
                    return true;
                }
                signerKey = providerKeys.FirstOrDefault(item => item.Id == receipt.KeyId);
            }

            if (signerKey is null                                                     ||
                !signerKey.IsValidAt(receipt.CountersignedAt)                         ||
                !signerKey.IsValidAt(ChargingStarted)                                 ||
                !signerKey.MaySign(POIKeyUsages.PriceStatements)                      ||
                (HistoricalPolicy?.IsRevoked(signerKey.Id, receipt.CountersignedAt) ?? false))
            {
                Verification = Invalid("Unauthorized, expired or compromised consent receipt countersigner!");
                return true;
            }

            if (!VerifiedTrustTransition.TryVerifySignature(receipt.Algorithm, signerKey, receipt.GetSigningBytes(), receipt.Value, out _))
            {
                Verification = Invalid("Invalid consent receipt countersignature!");
                return true;
            }

            var expectedTariffId = Tariff is null ? null : VerifiedChargingStation.IdOf(Tariff);
            var expectedOfferId  = Offer  is null ? null : VerifiedChargingStation.IdOf(Offer);

            if ((ChargingMode is not null && consent.ChargingMode        != ChargingMode) ||
                (providerId   is not null && consent.EMobilityProviderId != providerId)   ||
                consent.ChargingTariffId      != expectedTariffId                         ||
                consent.TariffSHA256          != expectedHashes.TariffSHA256              ||
                consent.PriceStatementDigest  != expectedHashes.PriceStatementDigest      ||
                consent.PriceStatementSHA256  != expectedHashes.PriceStatementSHA256      ||
                consent.ChargingTariffOfferId != expectedOfferId                          ||
                consent.OfferSHA256           != expectedHashes.OfferSHA256)
            {
                Verification = Invalid("Customer consent receipt does not bind the exact selected session terms!");
                return true;
            }

            var receiptDigest = receipt.Digest();

            if ((Policy?.ExpectedEphemeralKeyThumbprint is String expectedThumb && consent.EphemeralKey.Id != expectedThumb) ||
                (Policy?.ExpectedReceiptSHA256          is String expectedHash  && receiptDigest           != expectedHash))
            {
                Verification = Invalid("Customer consent receipt does not match the caller-pinned consent!");
                return true;
            }

            var pinned = Policy?.IsPinned == true;

            Verification = new CustomerConsentVerification(
                Status:                  pinned ? "driver-pinned-receipt-verified" : "bilateral-receipt-verified",
                Detail:                  pinned
                                             ? "Customer consent receipt verified against caller-pinned ephemeral consent and counterparty pre-start signature"
                                             : "Bilateral pre-start customer consent receipt verified",
                DriverOrigin:            pinned ? "caller-pinned" : "unpinned",
                Role:                    receipt.Role,
                Signer:                  receipt.Signer,
                KeyId:                   signerKey.Id,
                EphemeralKeyThumbprint:  consent.EphemeralKey.Id,
                ReceiptDigest:           receiptDigest,
                ConsentedAt:             consent.ConsentedAt,
                CountersignedAt:         receipt.CountersignedAt);

            return true;

        }

        #endregion

    }

}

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

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// A delegate called for every status statement a history takes.
    /// </summary>
    /// <param name="StatusStatement">The status statement.</param>
    public delegate void OnRoamingNetworkStatusStatementDelegate(RoamingNetworkStatusStatement StatusStatement);


    /// <summary>
    /// Privacy-preserving reservation metadata embedded in a <see cref="RoamingNetworkStatusStatement"/> whose operational
    /// status is <c>"reserved"</c> (SPECIFICATION.md, section 12.6). Holds no plaintext customer name, vehicle identifier
    /// or contract ID; an optional SHA-256 <see cref="HolderCommitment"/> lets a driver or EMSP prove reservation ownership
    /// in a dispute without disclosing personal data in public checkpoints.
    /// </summary>
    public sealed class POIStatusReservation : IEquatable<POIStatusReservation>
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of a standalone status reservation object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/statusReservation/v1";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {
            public const String Context              = "@context";
            public const String ReservationId        = "reservationId";
            public const String ExpiresAt            = "expiresAt";
            public const String EMobilityProviderId  = "eMobilityProviderId";
            public const String HolderCommitment     = "holderCommitment";
        }

        #endregion

        /// <summary>
        /// Opaque operator-assigned reservation identifier.
        /// </summary>
        public String                 ReservationId          { get; }

        /// <summary>
        /// Optional reservation expiry timestamp (UTC millisecond precision).
        /// </summary>
        public DateTimeOffset?        ExpiresAt              { get; }

        /// <summary>
        /// Optional canonical identification of the reserving e-mobility provider (e.g. DE-EMP).
        /// </summary>
        public EMobilityProvider_Id?  EMobilityProviderId    { get; }

        /// <summary>
        /// Optional 64-character lowercase hexadecimal SHA-256 commitment (e.g. SHA-256(salt || contractOrToken)).
        /// </summary>
        public String?                HolderCommitment       { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create privacy-preserving reservation metadata for a status statement.
        /// </summary>
        public POIStatusReservation(String                 ReservationId,
                                    DateTimeOffset?        ExpiresAt             = null,
                                    EMobilityProvider_Id?  EMobilityProviderId   = null,
                                    String?                HolderCommitment      = null)
        {

            if (String.IsNullOrWhiteSpace(ReservationId) || ReservationId.Trim() != ReservationId)
                throw new ArgumentException("A reservation requires a non-empty reservationId without leading or trailing whitespace!", nameof(ReservationId));

            if (HolderCommitment is not null &&
                (HolderCommitment.Length != 64 || HolderCommitment.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0))
            {
                throw new ArgumentException("The holderCommitment of a reservation must be 64 lowercase hexadecimal digits!", nameof(HolderCommitment));
            }

            this.ReservationId        = ReservationId;
            this.ExpiresAt            = ExpiresAt.HasValue
                                            ? DateTimeOffset.Parse(ExpiresAt.Value.ToISO8601(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
                                            : null;
            this.EMobilityProviderId  = EMobilityProviderId;
            this.HolderCommitment     = HolderCommitment;

        }

        #endregion


        #region (static) TryParse(JSON, out Reservation, out ErrorResponse, Embedded = false)

        /// <summary>
        /// Try to parse a JSON representation of a status reservation.
        /// </summary>
        public static Boolean TryParse(JObject                                         JSON,
                                       [NotNullWhen(true)]  out POIStatusReservation?  Reservation,
                                       [NotNullWhen(false)] out String?                ErrorResponse,
                                       Boolean                                         Embedded   = false)
        {

            Reservation = null;

            try
            {

                foreach (var property in JSON.Properties())
                    if (property.Name is not (PropertyKeys.Context or
                                              PropertyKeys.ReservationId or
                                              PropertyKeys.ExpiresAt or
                                              PropertyKeys.EMobilityProviderId or
                                              PropertyKeys.HolderCommitment))
                    {
                        ErrorResponse = $"Unknown property '{property.Name}' of a status reservation!";
                        return false;
                    }

                if (JSON[PropertyKeys.Context] is JToken context)
                {
                    if (Embedded)
                    {
                        ErrorResponse = "An embedded status reservation must not carry '@context'!";
                        return false;
                    }

                    if (context.Type != JTokenType.String || context.Value<String>() != JSONLDContext)
                    {
                        ErrorResponse = $"The JSON-LD context of a status reservation must be '{JSONLDContext}'!";
                        return false;
                    }
                }

                if (JSON[PropertyKeys.ReservationId]?.Type != JTokenType.String ||
                    JSON[PropertyKeys.ReservationId]!.Value<String>() is not String reservationId ||
                    String.IsNullOrWhiteSpace(reservationId) ||
                    reservationId.Trim() != reservationId)
                {
                    ErrorResponse = "A status reservation requires a non-empty reservationId without leading or trailing whitespace!";
                    return false;
                }

                DateTimeOffset? expiresAt = null;
                if (JSON[PropertyKeys.ExpiresAt] is JToken expiresToken)
                {
                    if (expiresToken.Type != JTokenType.String ||
                        expiresToken.Value<String>() is not String expiresText ||
                        !DateTimeOffset.TryParse(expiresText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedExpires) ||
                        parsedExpires.ToISO8601() != expiresText)
                    {
                        ErrorResponse = "The expiresAt of a status reservation must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                        return false;
                    }

                    expiresAt = parsedExpires;
                }

                EMobilityProvider_Id? providerId = null;
                if (JSON[PropertyKeys.EMobilityProviderId] is JToken providerToken)
                {
                    if (providerToken.Type != JTokenType.String ||
                        providerToken.Value<String>() is not String providerText ||
                        !EMobilityProvider_Id.TryParse(providerText, out var parsedProvider) ||
                        // Written as DE-EMP (SPECIFICATION.md, section 12.6): DE*EMP and DEEMP name the same provider, but not
                        // in the form signed.
                        parsedProvider.ToString(EMobilityProviderIdFormats.ISO_HYPHEN) != providerText)
                    {
                        ErrorResponse = "The eMobilityProviderId of a status reservation must be a canonical e-mobility provider identification!";
                        return false;
                    }

                    providerId = parsedProvider;
                }

                String? holderCommitment = null;
                if (JSON[PropertyKeys.HolderCommitment] is JToken commitmentToken)
                {
                    if (commitmentToken.Type != JTokenType.String ||
                        commitmentToken.Value<String>() is not String commitmentText ||
                        commitmentText.Length != 64 ||
                        commitmentText.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0)
                    {
                        ErrorResponse = "The holderCommitment of a status reservation must be 64 lowercase hexadecimal digits!";
                        return false;
                    }

                    holderCommitment = commitmentText;
                }

                Reservation    = new POIStatusReservation(reservationId, expiresAt, providerId, holderCommitment);
                ErrorResponse  = null;
                return true;

            }
            catch (Exception e)
            {
                Reservation    = null;
                ErrorResponse  = e.Message;
                return false;
            }

        }

        #endregion

        #region ToJSON(Embedded = false)

        /// <summary>
        /// Return the JSON representation of this status reservation.
        /// </summary>
        public JObject ToJSON(Boolean Embedded = false)
        {

            var json = new JObject();

            if (!Embedded)
                json.Add(PropertyKeys.Context, JSONLDContext);

            json.Add(PropertyKeys.ReservationId, ReservationId);

            if (ExpiresAt.HasValue)
                json.Add(PropertyKeys.ExpiresAt, ExpiresAt.Value.ToISO8601());

            if (EMobilityProviderId.HasValue)
                json.Add(PropertyKeys.EMobilityProviderId, EMobilityProviderId.Value.ToString(EMobilityProviderIdFormats.ISO_HYPHEN));

            if (HolderCommitment is not null)
                json.Add(PropertyKeys.HolderCommitment, HolderCommitment);

            return json;

        }

        #endregion

        #region IEquatable<POIStatusReservation>

        public Boolean Equals(POIStatusReservation? Other)
            => Other is not null &&
               ReservationId       == Other.ReservationId       &&
               ExpiresAt           == Other.ExpiresAt           &&
               EMobilityProviderId == Other.EMobilityProviderId &&
               HolderCommitment    == Other.HolderCommitment;

        public override Boolean Equals(Object? Object)
            => Object is POIStatusReservation other && Equals(other);

        public override Int32 GetHashCode()
            => HashCode.Combine(ReservationId, ExpiresAt, EMobilityProviderId, HolderCommitment);

        #endregion

    }


    /// <summary>
    /// An operational status statement (SPECIFICATION.md, section 12.6): the operational status, optional administrative
    /// status, and optional privacy-preserving reservation metadata of a charging pool, charging station or EVSE, signed by
    /// its charging station operator and chained per entity by sequence and previous digest for AFIR/SLA uptime audits and
    /// reservation dispute resolution (section 14.11).
    /// </summary>
    public sealed class RoamingNetworkStatusStatement
    {

        #region Data

        /// <summary>
        /// The role a status statement is signed in: by the charging station operator.
        /// </summary>
        public const String Role            = RoamingNetworkCommitSignatureRoles.ChargingStationOperator;

        /// <summary>
        /// The JSON-LD context of the object, part of its signature input and digest also where embedded.
        /// </summary>
        public const String JSONLDContext   = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/statusStatement/v1";

        /// <summary>
        /// The highest sequence of a status statement: 2^53 - 1, the highest integer every JSON reader holds exactly.
        /// </summary>
        public const UInt64 MaxSequence     = (1UL << 53) - 1;

        /// <summary>
        /// Canonical operational status values of an EVSE (SPECIFICATION.md, section 12.6).
        /// </summary>
        public static readonly ImmutableHashSet<String> EVSEStatuses = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "available", "blocked", "charging", "doorNotClosed", "error", "inDeployment",
            "inoperative", "occupied", "offline", "outOfOrder", "outOfService", "pluggedIn",
            "removed", "reserved", "unavailable", "unknown", "unspecified", "waitingForPlugin"
        );

        /// <summary>
        /// Canonical operational status values of a ChargingStation or ChargingPool (SPECIFICATION.md, section 12.6).
        /// </summary>
        public static readonly ImmutableHashSet<String> StationAndPoolStatuses = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "available", "charging", "error", "inDeployment", "offline", "outOfService",
            "partialAvailable", "planned", "removed", "reserved", "unknown", "unspecified"
        );

        /// <summary>
        /// Canonical administrative status values of an EVSE (SPECIFICATION.md, section 12.6).
        /// </summary>
        public static readonly ImmutableHashSet<String> EVSEAdminStatuses = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "blocked", "inDeployment", "internalUse", "operational", "outOfService", "planned", "unknown", "unspecified"
        );

        /// <summary>
        /// Canonical administrative status values of a ChargingStation or ChargingPool (SPECIFICATION.md, section 12.6).
        /// </summary>
        public static readonly ImmutableHashSet<String> StationAndPoolAdminStatuses = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "inDeployment", "internalUse", "operational", "outOfService", "planned", "unknown", "unspecified"
        );

        /// <summary>
        /// Operational status values counting as usable ("up") in availability audits when adminStatus is absent or "operational"
        /// (SPECIFICATION.md, section 14.11).
        /// </summary>
        public static readonly ImmutableHashSet<String> UsableStatuses = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "available", "partialAvailable", "charging", "reserved", "waitingForPlugin", "pluggedIn", "occupied"
        );

        private String? digest;

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {
            public const String  Context           = "@context";
            public const String  RoamingNetworkId  = "roamingNetworkId";
            public const String  EntityType        = "entityType";
            public const String  EntityId          = "entityId";
            public const String  Status            = "status";
            public const String  AdminStatus       = "adminStatus";
            public const String  Reservation       = "reservation";
            public const String  ValidFrom         = "validFrom";
            public const String  ValidUntil        = "validUntil";
            public const String  Sequence          = "sequence";
            public const String  Previous          = "previous";
            public const String  After             = "after";
            public const String  Role              = "role";
            public const String  Signer            = "signer";
            public const String  SignedAt          = "signedAt";
            public const String  Algorithm         = "algorithm";
            public const String  KeyId             = "keyId";
            public const String  Value             = "value";
        }

        #endregion


        /// <summary>
        /// The roaming network.
        /// </summary>
        public RoamingNetwork_Id             RoamingNetworkId    { get; }

        /// <summary>
        /// The type of the entity: ChargingPool, ChargingStation or EVSE.
        /// </summary>
        public String                        EntityType          { get; }

        /// <summary>
        /// The identification of the entity.
        /// </summary>
        public String                        EntityId            { get; }

        /// <summary>
        /// The canonical camelCase operational status of the entity.
        /// </summary>
        public String                        Status              { get; }

        /// <summary>
        /// The optional canonical camelCase administrative status of the entity.
        /// </summary>
        public String?                       AdminStatus         { get; }

        /// <summary>
        /// Optional privacy-preserving reservation details (present only when Status is "reserved").
        /// </summary>
        public POIStatusReservation?         Reservation         { get; }

        /// <summary>
        /// Since when it is valid, not before it was signed.
        /// </summary>
        public DateTimeOffset                ValidFrom           { get; }

        /// <summary>
        /// Until when it is valid, if it says: until the next statement of the entity otherwise.
        /// </summary>
        public DateTimeOffset?               ValidUntil          { get; }

        /// <summary>
        /// The position of this statement in the chain of the statements of the entity: 0 for the first one.
        /// </summary>
        public UInt64                        Sequence            { get; }

        /// <summary>
        /// The digest of the statement before, lowercase hex: absent for sequence 0.
        /// </summary>
        public String?                       Previous            { get; }

        /// <summary>
        /// The latest checkpoint the operator knew when it signed: the statement was made after it.
        /// </summary>
        public RoamingNetworkCheckpoint_Id?  After               { get; }

        /// <summary>
        /// The charging station operator signing it, the operator of the entity.
        /// </summary>
        public ChargingStationOperator_Id    Signer              { get; }

        /// <summary>
        /// When it was signed, signed as text: yyyy-MM-ddTHH:mm:ss.fffZ.
        /// </summary>
        public DateTimeOffset                SignedAt            { get; }

        /// <summary>
        /// The COSE name of the signature algorithm, e.g. ES256.
        /// </summary>
        public String                        Algorithm           { get; }

        /// <summary>
        /// The identification of the key: the @id of a signing key of the operator.
        /// </summary>
        public String                        KeyId               { get; }

        /// <summary>
        /// The signature value, canonical Base64.
        /// </summary>
        public String                        Value               { get; }

        /// <summary>
        /// Whether this statement classifies its covered interval as usable ("up") in availability audits
        /// (SPECIFICATION.md, section 14.11).
        /// </summary>
        public Boolean                       IsUsable
            => IsUsableStatus(Status, AdminStatus);

        /// <summary>
        /// The digest of this statement: the SHA-256 of its signature input, its signature value left out, as 64 lowercase
        /// hexadecimal digits.
        /// </summary>
        public String                        Digest
            => digest ??= Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(SignatureInput())));

        /// <summary>
        /// The leaf of this statement in the tree of a checkpoint: the 32 bytes of its digest.
        /// </summary>
        public Byte[]                        Leaf
            => Convert.FromHexString(Digest);

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a status statement of its parts; Create(…) signs a new one.
        /// </summary>
        public RoamingNetworkStatusStatement(RoamingNetwork_Id             RoamingNetworkId,
                                             String                        EntityType,
                                             String                        EntityId,
                                             String                        Status,
                                             String?                       AdminStatus,
                                             POIStatusReservation?         Reservation,
                                             DateTimeOffset                ValidFrom,
                                             DateTimeOffset?               ValidUntil,
                                             UInt64                        Sequence,
                                             String?                       Previous,
                                             RoamingNetworkCheckpoint_Id?  After,
                                             ChargingStationOperator_Id    Signer,
                                             DateTimeOffset                SignedAt,
                                             String                        Algorithm,
                                             String                        KeyId,
                                             String                        Value)
        {

            if (!IsEntityType(EntityType))
                throw new ArgumentException("A status statement is one of a ChargingPool, a ChargingStation or an EVSE.", nameof(EntityType));

            if (String.IsNullOrWhiteSpace(EntityId) || EntityId.Trim() != EntityId || OperatorOf(EntityType, EntityId) is not ChargingStationOperator_Id operatorId)
                throw new ArgumentException($"Invalid identification of {POIJSON.WithArticle(EntityType, false)}.", nameof(EntityId));

            if (operatorId != Signer)
                throw new ArgumentException($"A status statement of the {EntityType} '{EntityId}' is signed by its operator '{operatorId}'.", nameof(Signer));

            if (!IsValidStatus(EntityType, Status))
                throw new ArgumentException($"Invalid status '{Status}' of {POIJSON.WithArticle(EntityType, false)}.", nameof(Status));

            if (AdminStatus is not null && !IsValidAdminStatus(EntityType, AdminStatus))
                throw new ArgumentException($"Invalid adminStatus '{AdminStatus}' of {POIJSON.WithArticle(EntityType, false)}.", nameof(AdminStatus));

            if (Reservation is not null && Status != "reserved")
                throw new ArgumentException("A status statement may carry a reservation only when its status is 'reserved'.", nameof(Reservation));

            if (ValidFrom < SignedAt)
                throw new ArgumentException("A status statement is not valid before it was signed.", nameof(ValidFrom));

            if (ValidUntil.HasValue && ValidUntil.Value <= ValidFrom)
                throw new ArgumentException("A status statement must be valid until after it is valid from.", nameof(ValidUntil));

            if (Reservation?.ExpiresAt is DateTimeOffset expiresAt)
            {
                if (expiresAt < ValidFrom)
                    throw new ArgumentException("A reservation expiresAt must not be before validFrom.", nameof(Reservation));

                if (ValidUntil.HasValue && expiresAt > ValidUntil.Value)
                    throw new ArgumentException("A reservation expiresAt must not be after validUntil.", nameof(Reservation));
            }

            if (Sequence > MaxSequence)
                throw new ArgumentException($"A status statement sequence must not exceed {MaxSequence}.", nameof(Sequence));

            if ((Sequence == 0) != (Previous is null))
                throw new ArgumentException("A status statement names the digest of the one before it, unless it is the first one of its entity.", nameof(Previous));

            if (Previous is not null && !IsDigest(Previous))
                throw new ArgumentException("The digest of the statement before must be 64 lowercase hexadecimal digits.", nameof(Previous));

            if (String.IsNullOrWhiteSpace(Algorithm) || Algorithm.Trim() != Algorithm ||
                String.IsNullOrWhiteSpace(KeyId)     || KeyId.    Trim() != KeyId     ||
                String.IsNullOrEmpty(Value))
            {
                throw new ArgumentException("A status statement requires an algorithm, a key identification and a value.");
            }

            this.RoamingNetworkId  = RoamingNetworkId;
            this.EntityType        = EntityType;
            this.EntityId          = EntityId;
            this.Status            = Status;
            this.AdminStatus       = AdminStatus;
            this.Reservation       = Reservation;
            this.ValidFrom         = ValidFrom;
            this.ValidUntil        = ValidUntil;
            this.Sequence          = Sequence;
            this.Previous          = Previous;
            this.After             = After;
            this.Signer            = Signer;
            this.SignedAt          = SignedAt;
            this.Algorithm         = Algorithm;
            this.KeyId             = KeyId;
            this.Value             = Value;

        }

        #endregion


        #region (static) Create(PrivateKey, KeyId, Algorithm, RoamingNetworkId, EntityType, EntityId, Status, Sequence, Previous, AdminStatus = null, Reservation = null, SignedAt = null, ValidFrom = null, ValidUntil = null, After = null, Deterministic = true)

        /// <summary>
        /// Sign a new operational status statement of the given entity with a signing key of its charging station operator.
        /// </summary>
        public static RoamingNetworkStatusStatement Create(AsymmetricKeyParameter        PrivateKey,
                                                           String                        KeyId,
                                                           COSEAlgorithm                 Algorithm,
                                                           RoamingNetwork_Id             RoamingNetworkId,
                                                           String                        EntityType,
                                                           String                        EntityId,
                                                           String                        Status,
                                                           UInt64                        Sequence,
                                                           String?                       Previous,
                                                           String?                       AdminStatus     = null,
                                                           POIStatusReservation?         Reservation     = null,
                                                           DateTimeOffset?               SignedAt        = null,
                                                           DateTimeOffset?               ValidFrom       = null,
                                                           DateTimeOffset?               ValidUntil      = null,
                                                           RoamingNetworkCheckpoint_Id?  After           = null,
                                                           Boolean                       Deterministic   = true)
        {

            ArgumentNullException.ThrowIfNull(PrivateKey);

            if (!PrivateKey.IsPrivate)
                throw new ArgumentException("Signing requires a private asymmetric key.", nameof(PrivateKey));

            if (OperatorOf(EntityType, EntityId) is not ChargingStationOperator_Id operatorId)
                throw new ArgumentException($"Invalid identification of {POIJSON.WithArticle(EntityType, false)}.", nameof(EntityId));

            var signedAt   = Truncated(SignedAt ?? Timestamp.Now);

            var unsigned   = new RoamingNetworkStatusStatement(RoamingNetworkId,
                                                               EntityType,
                                                               EntityId,
                                                               Status,
                                                               AdminStatus,
                                                               Reservation,
                                                               ValidFrom.HasValue  ? Truncated(ValidFrom.Value)  : signedAt,
                                                               ValidUntil.HasValue ? Truncated(ValidUntil.Value) : null,
                                                               Sequence,
                                                               Previous,
                                                               After,
                                                               operatorId,
                                                               signedAt,
                                                               Algorithm.Name,
                                                               KeyId,
                                                               "-");

            var value      = Algorithm.Sign(unsigned.GetSigningBytes(), PrivateKey, Deterministic: Deterministic);

            return new RoamingNetworkStatusStatement(unsigned.RoamingNetworkId,
                                                     unsigned.EntityType,
                                                     unsigned.EntityId,
                                                     unsigned.Status,
                                                     unsigned.AdminStatus,
                                                     unsigned.Reservation,
                                                     unsigned.ValidFrom,
                                                     unsigned.ValidUntil,
                                                     unsigned.Sequence,
                                                     unsigned.Previous,
                                                     unsigned.After,
                                                     unsigned.Signer,
                                                     unsigned.SignedAt,
                                                     unsigned.Algorithm,
                                                     unsigned.KeyId,
                                                     Convert.ToBase64String(value));

        }

        #endregion

        #region IsValidAt(Timestamp) / IsOf(EntityType, EntityId) / Follows(Previous)

        /// <summary>
        /// Whether it is valid at the given time: not before its validFrom, and not after its validUntil, when it has one.
        /// </summary>
        public Boolean IsValidAt(DateTimeOffset Timestamp)
            => Timestamp >= ValidFrom &&
               (!ValidUntil.HasValue || Timestamp <= ValidUntil.Value);

        /// <summary>
        /// Whether it is a statement of the given entity.
        /// </summary>
        public Boolean IsOf(String  EntityType,
                            String  EntityId)
            => this.EntityType == EntityType &&
               this.EntityId   == EntityId;

        /// <summary>
        /// Whether this statement directly follows the given one of the same entity: one more in sequence, naming its digest.
        /// </summary>
        public Boolean Follows(RoamingNetworkStatusStatement Previous)
            => IsOf(Previous.EntityType, Previous.EntityId) &&
               Sequence      == Previous.Sequence + 1       &&
               this.Previous == Previous.Digest;

        #endregion

        #region VerifySignature(PublicKey, ExpectedKeyId, out ErrorResponse)

        /// <summary>
        /// Verify the signature of this status statement with the given public key and its expected key identification.
        /// </summary>
        public Boolean VerifySignature(AsymmetricKeyParameter            PublicKey,
                                       String                            ExpectedKeyId,
                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            ErrorResponse = null;

            try
            {

                ArgumentNullException.ThrowIfNull(PublicKey);

                if (PublicKey.IsPrivate)
                    throw new ArgumentException("Verification requires a public asymmetric key.", nameof(PublicKey));

                if (KeyId != ExpectedKeyId)
                    throw new ArgumentException("The key ID of the status statement does not match the expected key ID.");

                if (!COSEAlgorithm.TryParse(Algorithm, out var algorithm) || algorithm.Name != Algorithm)
                    throw new ArgumentException("Unknown or noncanonical signature algorithm.");

                var value = Convert.FromBase64String(Value);

                if (value.Length == 0 || Convert.ToBase64String(value) != Value)
                    throw new ArgumentException("The value must contain nonempty canonical standard Base64.");

                return algorithm.Verify(GetSigningBytes(), value, PublicKey, out ErrorResponse);

            }
            catch (Exception exception)
            {
                ErrorResponse = exception.Message;
                return false;
            }

        }

        #endregion

        #region TryVerify(SigningKeys, out ErrorResponse, At = null)

        /// <summary>
        /// Verify the signature of this status statement with the one of the given signing keys of its operator it names,
        /// which must be valid when it was signed and may sign status statements (POIKeyUsages.StatusStatements); and, when a
        /// time is given, valid then as well.
        /// </summary>
        public Boolean TryVerify(IEnumerable<POIPublicKey>         SigningKeys,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At   = null)
        {

            if (!TryGetSigningKey(SigningKeys, out var signingKey, out ErrorResponse, At))
                return false;

            if (!VerifySignature(signingKey.Key.ToPublicKey(), signingKey.Id, out var signatureError))
            {
                ErrorResponse = $"The signature of the status statement is invalid: {signatureError}";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (internal) TryGetSigningKey(SigningKeys, out SigningKey, out ErrorResponse, At = null)

        /// <summary>
        /// The one of the given signing keys of its operator this status statement names, when it may have signed it, as
        /// TryVerify(SigningKeys, …) checks it; the signature is not verified.
        /// </summary>
        /// <param name="SigningKeys">The signing keys of the charging station operator of the entity.</param>
        /// <param name="SigningKey">The signing key.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When the key must be valid as well, if anything.</param>
        internal Boolean TryGetSigningKey(IEnumerable<POIPublicKey>               SigningKeys,
                                          [NotNullWhen(true)]  out POIPublicKey?  SigningKey,
                                          [NotNullWhen(false)] out String?        ErrorResponse,
                                          DateTimeOffset?                         At   = null)
        {

            SigningKey = null;

            if (SigningKeys.FirstOrDefault(signingKey => signingKey.Id == KeyId) is not POIPublicKey signingKey)
            {
                ErrorResponse = $"The key '{KeyId}' of the status statement is no signing key of the charging station operator '{Signer}'!";
                return false;
            }

            if (!signingKey.IsValidAt(SignedAt))
            {
                ErrorResponse = $"The signing key '{KeyId}' of the charging station operator '{Signer}' is not valid at {SignedAt.ToISO8601()}, when the status statement was signed!";
                return false;
            }

            if (At is DateTimeOffset at && !signingKey.IsValidAt(at))
            {
                ErrorResponse = $"The signing key '{KeyId}' of the charging station operator '{Signer}' is not valid at {at.ToISO8601()}: a status statement is valid no longer than its key!";
                return false;
            }

            if (!signingKey.MaySign(POIKeyUsages.StatusStatements))
            {
                ErrorResponse = $"The signing key '{KeyId}' of the charging station operator '{Signer}' may not sign '{POIKeyUsages.StatusStatements}', only {String.Join(", ", signingKey.Usages.Select(usage => $"'{usage}'"))}!";
                return false;
            }

            if (signingKey.Key.Algorithm is { } restricted && Algorithm != restricted.Name)
            {
                ErrorResponse = $"The signature algorithm '{Algorithm}' differs from the key's algorithm restriction '{restricted.Name}'!";
                return false;
            }

            SigningKey    = signingKey;
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryVerify(Proof, out ErrorResponse, At = null) / TryVerify(Proof, TrustedIdentityKeyIds, …)

        /// <summary>
        /// Verify this status statement against what the given proof of a charging station gives (SPECIFICATION.md, section 12.6).
        /// </summary>
        public Boolean TryVerify(RoamingNetworkProof               Proof,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At   = null)
        {

            var at = At ?? Timestamp.Now;

            if (RoamingNetworkId.ToString() != Proof.RoamingNetwork[POI.RoamingNetwork.BasePropertyKeys.Id]?.Value<String>())
            {
                ErrorResponse = $"The status statement is one of the roaming network '{RoamingNetworkId}'!";
                return false;
            }

            if (!IsValidAt(at))
            {
                ErrorResponse = $"The status statement is not valid at {at.ToISO8601()}: it is valid from {ValidFrom.ToISO8601()}{(ValidUntil.HasValue ? $" until {ValidUntil.Value.ToISO8601()}" : "")}!";
                return false;
            }

            if (Proof.Given(POI.RoamingNetwork.PropertyKeys.ChargingStationOperators).FirstOrDefault(chargingStationOperator => Id(chargingStationOperator) == Signer.ToString()) is not JObject operatorJSON)
            {
                ErrorResponse = $"The proof gives no charging station operator '{Signer}'!";
                return false;
            }

            var given = EntityType switch {
                            nameof(ChargingPool)     => Proof.GivenBelow(operatorJSON, ChargingStationOperator.PropertyKeys.ChargingPools),
                            nameof(ChargingStation)  => Proof.GivenBelow(operatorJSON, ChargingStationOperator.PropertyKeys.ChargingPools, ChargingPool.PropertyKeys.ChargingStations),
                            _                        => Proof.GivenBelow(operatorJSON, ChargingStationOperator.PropertyKeys.ChargingPools, ChargingPool.PropertyKeys.ChargingStations, ChargingStation.PropertyKeys.EVSEs)
                        };

            if (!given.Any(entity => Id(entity) == EntityId))
            {
                ErrorResponse = $"The proof gives no {EntityType} '{EntityId}' of the charging station operator '{Signer}'!";
                return false;
            }

            if (!POIPartyKeys.TryParse(operatorJSON, out var signingKeys, out _, out var keysError))
            {
                ErrorResponse = $"The keys of the charging station operator '{Signer}' in the proof are invalid: {keysError}";
                return false;
            }

            return TryVerify(signingKeys, out ErrorResponse, at);

        }

        /// <summary>
        /// Verify this status statement offline against a station proof and trusted RNO identity keys.
        /// </summary>
        public Boolean TryVerify(RoamingNetworkProof                                   Proof,
                                 IEnumerable<String>                                   TrustedIdentityKeyIds,
                                 [NotNullWhen(true)]  out RoamingNetworkAttestation?   Attestation,
                                 [NotNullWhen(false)] out String?                      ErrorResponse,
                                 DateTimeOffset?                                       At             = null,
                                 Byte                                                  MinConsensus   = 1)
        {

            var at = At ?? Timestamp.Now;

            if (!Proof.Verify(TrustedIdentityKeyIds, out Attestation, out ErrorResponse, at, MinConsensus))
                return false;

            if (!TryVerify(Proof, out ErrorResponse, at))
            {
                Attestation = null;
                return false;
            }

            return true;

        }

        #endregion

        #region GetSigningBytes() / SignatureInput()

        /// <summary>
        /// The signature input of this status statement, as Styx canonical JSON: its JSON-LD context and its signed fields,
        /// without its value.
        /// </summary>
        public Byte[] GetSigningBytes()
        {

            if (!COSEAlgorithm.TryParse(Algorithm, out var algorithm) || !algorithm.IsSupportedForSigning)
                throw new ArgumentException("The algorithm is not supported for asymmetric signing.");

            return CanonicalJSON.ToUTF8Bytes(SignatureInput());

        }

        private JObject SignatureInput()
        {

            var json = Content();

            json.AddFirst(new JProperty(PropertyKeys.KeyId,      KeyId));
            json.AddFirst(new JProperty(PropertyKeys.Algorithm,  Algorithm));
            json.AddFirst(new JProperty(PropertyKeys.Context,    JSONLDContext));

            return json;

        }

        #endregion


        #region (static) IsEntityType / IsValidStatus / IsValidAdminStatus / IsUsableStatus / OperatorOf / InOrder / RootOf

        /// <summary>
        /// Whether the given entity type has an operational status statement: ChargingPool, ChargingStation or EVSE.
        /// </summary>
        public static Boolean IsEntityType(String? EntityType)
            => EntityType is nameof(ChargingPool) or nameof(ChargingStation) or nameof(EVSE);

        /// <summary>
        /// Whether the given text is a canonical camelCase operational status of the given entity type.
        /// </summary>
        public static Boolean IsValidStatus(String EntityType, String? Status)
            => Status is not null && EntityType switch {
                   nameof(EVSE)             => EVSEStatuses.          Contains(Status),
                   nameof(ChargingStation) or
                   nameof(ChargingPool)     => StationAndPoolStatuses.Contains(Status),
                   _                        => false
               };

        /// <summary>
        /// Whether the given text is a canonical camelCase administrative status of the given entity type.
        /// </summary>
        public static Boolean IsValidAdminStatus(String EntityType, String? AdminStatus)
            => AdminStatus is not null && EntityType switch {
                   nameof(EVSE)             => EVSEAdminStatuses.          Contains(AdminStatus),
                   nameof(ChargingStation) or
                   nameof(ChargingPool)     => StationAndPoolAdminStatuses.Contains(AdminStatus),
                   _                        => false
               };

        /// <summary>
        /// Whether the given status and optional adminStatus count as usable ("up") in availability audits
        /// (SPECIFICATION.md, section 14.11).
        /// </summary>
        public static Boolean IsUsableStatus(String Status, String? AdminStatus)
            => (AdminStatus is null or "operational") &&
               UsableStatuses.Contains(Status);

        /// <summary>
        /// The charging station operator of the given charging pool, charging station or EVSE, by its identification,
        /// or null when it is none.
        /// </summary>
        public static ChargingStationOperator_Id? OperatorOf(String  EntityType,
                                                             String  EntityId)
            => RoamingNetworkPriceStatement.OperatorOf(EntityType, EntityId);

        /// <summary>
        /// The given status statements in the order of the leaves of a checkpoint: by their entity types and identifications
        /// in ordinal order, then by their sequences; each one once.
        /// </summary>
        public static IReadOnlyList<RoamingNetworkStatusStatement> InOrder(IEnumerable<RoamingNetworkStatusStatement> StatusStatements)
            => [ .. StatusStatements.DistinctBy(statusStatement => statusStatement.Digest).
                                     OrderBy   (statusStatement => statusStatement.EntityType, StringComparer.Ordinal).
                                     ThenBy    (statusStatement => statusStatement.EntityId,   StringComparer.Ordinal).
                                     ThenBy    (statusStatement => statusStatement.Sequence).
                                     ThenBy    (statusStatement => statusStatement.Digest,     StringComparer.Ordinal) ];

        /// <summary>
        /// The Merkle tree hash of the given status statements, already in the order of a checkpoint, with the identification
        /// hash of its epoch: each leaf the 32 bytes of the digest of a statement, in lowercase hexadecimal digits.
        /// </summary>
        public static String RootOf(IReadOnlyList<RoamingNetworkStatusStatement>  OrderedStatusStatements,
                                    ETagHashAlgorithm                             IdentificationHash   = ETagHashAlgorithm.SHA256)
            => Convert.ToHexStringLower(POIMerkleTree.RootOfLeafHashes(IdentificationHash,
                                                                       [ .. OrderedStatusStatements.Select(statusStatement => POIMerkleTree.LeafHash(IdentificationHash, statusStatement.Leaf)) ]));

        #endregion


        #region (static) TryParse(Text / JSON / CBOR, out StatusStatement, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON text of a status statement.
        /// </summary>
        public static Boolean TryParse(String                                                   Text,
                                       [NotNullWhen(true)]  out RoamingNetworkStatusStatement?  StatusStatement,
                                       [NotNullWhen(false)] out String?                         ErrorResponse)
        {

            StatusStatement = null;

            try
            {

                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "The given JSON text must be a JSON object!";
                    return false;
                }

                return TryParse(json, out StatusStatement, out ErrorResponse);

            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }

        }

        /// <summary>
        /// Try to parse the given JSON representation of a status statement. Its signature is not verified here.
        /// </summary>
        public static Boolean TryParse(JObject                                                  JSON,
                                       [NotNullWhen(true)]  out RoamingNetworkStatusStatement?  StatusStatement,
                                       [NotNullWhen(false)] out String?                         ErrorResponse)
        {

            StatusStatement = null;

            try
            {

                foreach (var property in JSON.Properties())
                    if (property.Name is not (PropertyKeys.Context or
                                              PropertyKeys.RoamingNetworkId or PropertyKeys.EntityType or PropertyKeys.EntityId or
                                              PropertyKeys.Status or PropertyKeys.AdminStatus or PropertyKeys.Reservation or
                                              PropertyKeys.ValidFrom or PropertyKeys.ValidUntil or PropertyKeys.Sequence or PropertyKeys.Previous or
                                              PropertyKeys.After or PropertyKeys.Role or PropertyKeys.Signer or PropertyKeys.SignedAt or
                                              PropertyKeys.Algorithm or PropertyKeys.KeyId or PropertyKeys.Value))
                    {
                        ErrorResponse = $"Unknown property '{property.Name}' of a status statement!";
                        return false;
                    }

                if (JSON[PropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of the status statement must be '{JSONLDContext}'!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.RoamingNetworkId) is not String roamingNetworkText ||
                    String.IsNullOrWhiteSpace(roamingNetworkText) ||
                    roamingNetworkText.Trim() != roamingNetworkText ||
                    !RoamingNetwork_Id.TryParse(roamingNetworkText, out var roamingNetworkId) ||
                    roamingNetworkId.ToString() != roamingNetworkText)
                {
                    ErrorResponse = "Missing or invalid roaming network identification of the status statement!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.EntityType) is not String entityType || !IsEntityType(entityType))
                {
                    ErrorResponse = "The entity type of a status statement must be ChargingPool, ChargingStation or EVSE!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.EntityId) is not String entityId ||
                    String.IsNullOrWhiteSpace(entityId) ||
                    entityId.Trim() != entityId ||
                    OperatorOf(entityType, entityId) is not ChargingStationOperator_Id operatorId)
                {
                    ErrorResponse = $"Missing or invalid identification of the {entityType} of the status statement!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.Status) is not String status || !IsValidStatus(entityType, status))
                {
                    ErrorResponse = $"Missing or invalid operational status of the {entityType} status statement!";
                    return false;
                }

                String? adminStatus = null;
                if (JSON[PropertyKeys.AdminStatus] is JToken adminToken)
                {
                    if (adminToken.Type != JTokenType.String ||
                        adminToken.Value<String>() is not String parsedAdmin ||
                        !IsValidAdminStatus(entityType, parsedAdmin))
                    {
                        ErrorResponse = $"Invalid administrative status of the {entityType} status statement!";
                        return false;
                    }

                    adminStatus = parsedAdmin;
                }

                POIStatusReservation? reservation = null;
                if (JSON[PropertyKeys.Reservation] is JToken reservationToken)
                {
                    if (status != "reserved")
                    {
                        ErrorResponse = "A status statement may carry a reservation only when its status is 'reserved'!";
                        return false;
                    }

                    if (reservationToken is not JObject reservationObject)
                    {
                        ErrorResponse = "The reservation of a status statement must be a JSON object!";
                        return false;
                    }

                    if (!POIStatusReservation.TryParse(reservationObject, out reservation, out var reservationError, Embedded: true))
                    {
                        ErrorResponse = "Invalid reservation of the status statement: " + reservationError;
                        return false;
                    }
                }

                if (!TryParseTimestamp(JSON, PropertyKeys.ValidFrom, out var validFrom) || !validFrom.HasValue)
                {
                    ErrorResponse = "The beginning of the validity must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                    return false;
                }

                if (!TryParseTimestamp(JSON, PropertyKeys.ValidUntil, out var validUntil))
                {
                    ErrorResponse = "The end of the validity must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                    return false;
                }

                if (JSON[PropertyKeys.Sequence] is not JValue { Type: JTokenType.Integer } sequenceJSON ||
                    sequenceJSON.Value is System.Numerics.BigInteger                                  ||
                    sequenceJSON.AsDecimal() < 0 || sequenceJSON.AsDecimal() > MaxSequence)
                {
                    ErrorResponse = "Missing or invalid sequence!";
                    return false;
                }

                var sequence = sequenceJSON.Value<UInt64>();

                String? previous = null;
                if (JSON[PropertyKeys.Previous] is JToken previousJSON)
                {
                    if (previousJSON.Type != JTokenType.String || !IsDigest(previousJSON.Value<String>()))
                    {
                        ErrorResponse = "The digest of the statement before must be 64 lowercase hexadecimal digits!";
                        return false;
                    }

                    previous = previousJSON.Value<String>();
                }

                if ((sequence == 0) != (previous is null))
                {
                    ErrorResponse = "A status statement names the digest of the one before it, unless it is the first one of its entity!";
                    return false;
                }

                RoamingNetworkCheckpoint_Id? after = null;
                if (JSON[PropertyKeys.After] is JToken afterJSON)
                {
                    if (afterJSON.Type != JTokenType.String ||
                        afterJSON.Value<String>() is not String afterText ||
                        !RoamingNetworkCheckpoint_Id.TryParse(afterText, out var afterId) ||
                        afterId.ToString() != afterText)
                    {
                        ErrorResponse = "The checkpoint a status statement was made after must be a checkpoint identification!";
                        return false;
                    }

                    after = afterId;
                }

                if (Text(JSON, PropertyKeys.Role) != Role)
                {
                    ErrorResponse = $"A status statement is signed in the role '{Role}'!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.Signer) != operatorId.ToString())
                {
                    ErrorResponse = $"A status statement of the {entityType} '{entityId}' is signed by its operator '{operatorId}'!";
                    return false;
                }

                if (!TryParseTimestamp(JSON, PropertyKeys.SignedAt, out var signedAt) || !signedAt.HasValue)
                {
                    ErrorResponse = "The signing timestamp must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.Algorithm) is not String algorithm || String.IsNullOrWhiteSpace(algorithm) || algorithm.Trim() != algorithm ||
                    Text(JSON, PropertyKeys.KeyId)     is not String keyId     || String.IsNullOrWhiteSpace(keyId)     || keyId.    Trim() != keyId     ||
                    Text(JSON, PropertyKeys.Value)     is not String value     || value.Length == 0)
                {
                    ErrorResponse = "A status statement requires an algorithm, a key identification and a value!";
                    return false;
                }

                if (validFrom.Value < signedAt.Value)
                {
                    ErrorResponse = "A status statement is not valid before it was signed!";
                    return false;
                }

                if (validUntil.HasValue && validUntil.Value <= validFrom.Value)
                {
                    ErrorResponse = "A status statement must be valid until after it is valid from!";
                    return false;
                }

                if (reservation?.ExpiresAt is DateTimeOffset expiresAt)
                {
                    if (expiresAt < validFrom.Value)
                    {
                        ErrorResponse = "The reservation expiresAt must not be before validFrom!";
                        return false;
                    }

                    if (validUntil.HasValue && expiresAt > validUntil.Value)
                    {
                        ErrorResponse = "The reservation expiresAt must not be after validUntil!";
                        return false;
                    }
                }

                StatusStatement = new RoamingNetworkStatusStatement(roamingNetworkId,
                                                                    entityType,
                                                                    entityId,
                                                                    status,
                                                                    adminStatus,
                                                                    reservation,
                                                                    validFrom.Value,
                                                                    validUntil,
                                                                    sequence,
                                                                    previous,
                                                                    after,
                                                                    operatorId,
                                                                    signedAt.Value,
                                                                    algorithm,
                                                                    keyId,
                                                                    value);

                ErrorResponse   = null;
                return true;

            }
            catch (Exception e)
            {
                StatusStatement = null;
                ErrorResponse   = e.Message;
                return false;
            }

        }

        /// <summary>
        /// Try to parse the given CBOR representation of a status statement.
        /// </summary>
        public static Boolean TryParse(CBORValue                                                CBOR,
                                       [NotNullWhen(true)]  out RoamingNetworkStatusStatement?  StatusStatement,
                                       [NotNullWhen(false)] out String?                         ErrorResponse)
        {

            StatusStatement = null;

            try
            {

                if (CBOR.Kind != CBORValueKind.Map || CBORJSON.ToJSON(CBOR) is not JObject json)
                {
                    ErrorResponse = "The CBOR representation of a status statement must be a map with text keys!";
                    return false;
                }

                return TryParse(json, out StatusStatement, out ErrorResponse);

            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }

        }

        #endregion

        #region ToJSON / ToCBOR / Content

        /// <summary>
        /// Return the JSON representation of this status statement.
        /// </summary>
        public JObject ToJSON(Boolean                                                          Embedded                          = false,
                              CustomJObjectSerializerDelegate<RoamingNetworkStatusStatement>?  CustomStatusStatementSerializer   = null)
        {

            var json = Content();

            if (!Embedded)
                json.AddFirst(new JProperty(PropertyKeys.Context, JSONLDContext));

            json.Add(PropertyKeys.Algorithm,  Algorithm);
            json.Add(PropertyKeys.KeyId,      KeyId);
            json.Add(PropertyKeys.Value,      Value);

            return CustomStatusStatementSerializer is not null
                       ? CustomStatusStatementSerializer(this, json)
                       : json;

        }

        /// <summary>
        /// Return the CBOR representation of this status statement.
        /// </summary>
        public CBORValue ToCBOR(Boolean                                                       Embedded                          = false,
                                CustomCBORSerializerDelegate<RoamingNetworkStatusStatement>?  CustomStatusStatementSerializer   = null)
        {

            var cbor = new CBORMap();

            if (!Embedded)
                cbor.Add(CBORValue.FromText(PropertyKeys.Context),           CBORValue.FromText(JSONLDContext));

            cbor.Add(CBORValue.FromText(PropertyKeys.RoamingNetworkId),      CBORValue.FromText(RoamingNetworkId.ToString()));
            cbor.Add(CBORValue.FromText(PropertyKeys.EntityType),            CBORValue.FromText(EntityType));
            cbor.Add(CBORValue.FromText(PropertyKeys.EntityId),              CBORValue.FromText(EntityId));
            cbor.Add(CBORValue.FromText(PropertyKeys.Status),                CBORValue.FromText(Status));

            if (AdminStatus is not null)
                cbor.Add(CBORValue.FromText(PropertyKeys.AdminStatus),       CBORValue.FromText(AdminStatus));

            if (Reservation is not null)
                cbor.Add(CBORValue.FromText(PropertyKeys.Reservation),       CBORJSON.ToCBOR(Reservation.ToJSON(Embedded: true)));

            cbor.Add(CBORValue.FromText(PropertyKeys.ValidFrom),             CBORValue.FromText(ValidFrom.ToISO8601()));

            if (ValidUntil.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.ValidUntil),        CBORValue.FromText(ValidUntil.Value.ToISO8601()));

            cbor.Add(CBORValue.FromText(PropertyKeys.Sequence),              CBORValue.FromUInt64(Sequence));

            if (Previous is not null)
                cbor.Add(CBORValue.FromText(PropertyKeys.Previous),          CBORValue.FromText(Previous));

            if (After.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.After),             CBORValue.FromText(After.Value.ToString()));

            cbor.Add(CBORValue.FromText(PropertyKeys.Role),                  CBORValue.FromText(Role));
            cbor.Add(CBORValue.FromText(PropertyKeys.Signer),                CBORValue.FromText(Signer.ToString()));
            cbor.Add(CBORValue.FromText(PropertyKeys.SignedAt),              CBORValue.FromText(SignedAt.ToISO8601()));
            cbor.Add(CBORValue.FromText(PropertyKeys.Algorithm),             CBORValue.FromText(Algorithm));
            cbor.Add(CBORValue.FromText(PropertyKeys.KeyId),                 CBORValue.FromText(KeyId));
            cbor.Add(CBORValue.FromText(PropertyKeys.Value),                 CBORValue.FromText(Value));

            return CustomStatusStatementSerializer is not null
                       ? CustomStatusStatementSerializer(this, cbor)
                       : cbor;

        }

        private JObject Content()
        {

            var json = new JObject(
                           new JProperty(PropertyKeys.RoamingNetworkId,  RoamingNetworkId.ToString()),
                           new JProperty(PropertyKeys.EntityType,        EntityType),
                           new JProperty(PropertyKeys.EntityId,          EntityId),
                           new JProperty(PropertyKeys.Status,            Status)
                       );

            if (AdminStatus is not null)
                json.Add(PropertyKeys.AdminStatus,  AdminStatus);

            if (Reservation is not null)
                json.Add(PropertyKeys.Reservation,  Reservation.ToJSON(Embedded: true));

            json.Add(PropertyKeys.ValidFrom,        ValidFrom.ToISO8601());

            if (ValidUntil.HasValue)
                json.Add(PropertyKeys.ValidUntil,   ValidUntil.Value.ToISO8601());

            json.Add(PropertyKeys.Sequence,         Sequence);

            if (Previous is not null)
                json.Add(PropertyKeys.Previous,     Previous);

            if (After.HasValue)
                json.Add(PropertyKeys.After,        After.Value.ToString());

            json.Add(PropertyKeys.Role,             Role);
            json.Add(PropertyKeys.Signer,           Signer.ToString());
            json.Add(PropertyKeys.SignedAt,         SignedAt.ToISO8601());

            return json;

        }

        #endregion

        #region (private static) Helpers

        private static Boolean IsDigest(String? Text)
            => Text is not null &&
               Text.Length == 64 &&
               Text.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

        private static String? Id(JObject Entity)
            => Entity[POI.RoamingNetwork.BasePropertyKeys.Id]?.Type == JTokenType.String
                   ? Entity[POI.RoamingNetwork.BasePropertyKeys.Id]!.Value<String>()
                   : null;

        private static DateTimeOffset Truncated(DateTimeOffset Timestamp)
            => DateTimeOffset.Parse(Timestamp.ToISO8601(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

        private static String? Text(JObject JSON, String PropertyName)
            => JSON[PropertyName]?.Type == JTokenType.String
                   ? JSON[PropertyName]!.Value<String>()
                   : null;

        private static Boolean TryParseTimestamp(JObject              JSON,
                                                 String               PropertyName,
                                                 out DateTimeOffset?  Timestamp)
        {

            Timestamp = null;

            if (JSON[PropertyName] is null)
                return true;

            if (Text(JSON, PropertyName) is not String text ||
                !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp) ||
                timestamp.ToISO8601() != text)
            {
                return false;
            }

            Timestamp = timestamp;
            return true;

        }

        #endregion

        #region (override) ToString()

        public override String ToString()
            => $"Status statement {Sequence} ({Status}{(AdminStatus is not null ? $"/{AdminStatus}" : "")}) of the {EntityType} '{EntityId}' by '{Signer}', valid from {ValidFrom.ToISO8601()}{(ValidUntil.HasValue ? $" until {ValidUntil.Value.ToISO8601()}" : "")}";

        #endregion

    }

}

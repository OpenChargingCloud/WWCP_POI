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
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.EdEC;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.TeleTrust;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The format a measurement public key is given in, named explicitly: a 64 digit @id never tells how it was derived.
    /// </summary>
    public enum MeasurementKeyFormat
    {

        /// <summary>
        /// A DER encoded SubjectPublicKeyInfo, identified by its SHA-256, as a proof gives the keys of an energy meter.
        /// </summary>
        SPKIDER,

        /// <summary>
        /// A deterministically encoded COSE key, identified by its SHA-256 thumbprint (RFC 9679).
        /// </summary>
        COSEKey

    }


    /// <summary>
    /// Which measurement signer on the proven charging station a verification request addresses explicitly (SPECIFICATION.md,
    /// section 14.1): a verifier never falls back from one source to another.
    /// </summary>
    public enum MeasurementKeySource
    {

        /// <summary>
        /// The energy meter directly embedded in the selected EVSE ("evse-meter", default).
        /// </summary>
        EVSEMeter,

        /// <summary>
        /// An energy meter embedded in the charging station's energyMeters array ("station-meter").
        /// </summary>
        StationMeter,

        /// <summary>
        /// The charging station signing measurements itself ("charging-station").
        /// </summary>
        ChargingStation

    }


    /// <summary>
    /// Extension methods for <see cref="MeasurementKeySource"/>.
    /// </summary>
    public static class MeasurementKeySourceExtensions
    {

        /// <summary>
        /// The wire name of the measurement key source (SPECIFICATION.md, section 14.1).
        /// </summary>
        public static String ToText(this MeasurementKeySource Source)

            => Source switch {
                   MeasurementKeySource.EVSEMeter        => "evse-meter",
                   MeasurementKeySource.StationMeter     => "station-meter",
                   MeasurementKeySource.ChargingStation  => "charging-station",
                   _                                     => "evse-meter"
               };

        /// <summary>
        /// Try to parse the wire name of a measurement key source; null selects the default ("evse-meter").
        /// </summary>
        public static Boolean TryParse(String?                   Text,
                                       out MeasurementKeySource  Source)
        {

            switch (Text)
            {

                case null:
                case "evse-meter":
                    Source = MeasurementKeySource.EVSEMeter;
                    return true;

                case "station-meter":
                    Source = MeasurementKeySource.StationMeter;
                    return true;

                case "charging-station":
                    Source = MeasurementKeySource.ChargingStation;
                    return true;

                default:
                    Source = MeasurementKeySource.EVSEMeter;
                    return false;

            }

        }

    }


    /// <summary>
    /// Why a measurement public key is not bound to an EVSE (WWCP_POI.TS MeasurementKeyError).
    /// </summary>
    public enum MeasurementKeyProblem
    {

        /// <summary>
        /// The requested source on the EVSE or charging station names no energy meter or measurement keys.
        /// </summary>
        MissingMeter,

        /// <summary>
        /// The energy meter or charging station identity does not match the serial number or @id asked for.
        /// </summary>
        IdentityMismatch,

        /// <summary>
        /// Not exactly one meter or key of the requested source is selected.
        /// </summary>
        AmbiguousKey,

        /// <summary>
        /// A key of an algorithm, curve or key type not supported for measurement verification.
        /// </summary>
        UnsupportedKey,

        /// <summary>
        /// A key or its X.509 certificate chain not valid as given, e.g. malformed DER/CBOR, off-curve, expired or not matching its @id.
        /// </summary>
        InvalidKey,

        /// <summary>
        /// The selected meter or charging station does not declare the requested signatureMethod (e.g. OCMF or EDL40).
        /// </summary>
        UnsupportedSignatureMethod,

        /// <summary>
        /// A required X.509 certificate chain is missing or does not terminate at a caller-trusted CA certificate.
        /// </summary>
        UntrustedCertificate

    }


    /// <summary>
    /// A public key an energy meter or charging station signs its measurements with, as a verifier uses it
    /// (SPECIFICATION.md, section 14.1; WWCP_POI.TS MeasurementPublicKey): normalized to a canonical COSE_Key (with its
    /// RFC 9679 SHA-256 thumbprint) for COSE-representable curves and ML-DSA, or to a canonical uncompressed DER
    /// SubjectPublicKeyInfo (with its SHA-256) for non-COSE metrology prime curves such as secp192r1.
    /// </summary>
    public sealed class VerifiedMeasurementPublicKey
    {

        #region Data

        /// <summary>
        /// The scheme of an @id that is the SHA-256 of a DER encoded SubjectPublicKeyInfo.
        /// </summary>
        public const String SHA256OfSPKI           = "sha256-spki";

        /// <summary>
        /// The scheme of an @id that is the SHA-256 thumbprint of a COSE key (RFC 9679).
        /// </summary>
        public const String SHA256COSEThumbprint   = "sha256-cose-key-thumbprint";

        /// <summary>
        /// ECDSA over secp256r1 (P-256).
        /// </summary>
        public const String ECDSAsecp256r1         = "ECDSA-secp256r1";

        /// <summary>
        /// The refusal of a declared algorithm that is not the one of the key.
        /// </summary>
        public const String AlgorithmMismatch      = "The declared measurement key algorithm does not match the key!";

        private static readonly ImmutableArray<String> COSEEncodings  = [ "COSE_Key", "CBOR", "base64" ];
        private static readonly ImmutableArray<String> SPKIEncodings  = [ "SubjectPublicKeyInfo", "DER", "base64" ];

        private sealed record SupportedECSpec(DerObjectIdentifier  OID,
                                              String               CurveName,
                                              String               Algorithm,
                                              Int32?               COSECurveId,
                                              X9ECParameters       Parameters,
                                              Int32                FieldSize);

        private static SupportedECSpec SpecOf(DerObjectIdentifier OID, String CurveName, Int32? COSECurveId)
        {
            var parameters = SecNamedCurves.      GetByOid(OID) ??
                             TeleTrusTNamedCurves.GetByOid(OID) ??
                             ECNamedCurveTable.   GetByOid(OID) ??
                             throw new InvalidOperationException($"Missing BouncyCastle curve parameters for '{CurveName}' ({OID.Id})!");
            return new SupportedECSpec(OID, CurveName, $"ECDSA-{CurveName}", COSECurveId, parameters, (parameters.Curve.FieldSize + 7) / 8);
        }

        private static readonly IReadOnlyDictionary<String, SupportedECSpec> SupportedECCurvesByOID =
            new[] {
                // COSE EC2 prime curves (RFC 9053, RFC 8812, RFC 9864)
                SpecOf(X9ObjectIdentifiers.       Prime256v1,      "secp256r1",       1),
                SpecOf(SecObjectIdentifiers.      SecP384r1,       "secp384r1",       2),
                SpecOf(SecObjectIdentifiers.      SecP521r1,       "secp521r1",       3),
                SpecOf(SecObjectIdentifiers.      SecP256k1,       "secp256k1",       8),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP256R1, "brainpoolP256r1", 256),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP320R1, "brainpoolP320r1", 257),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP384R1, "brainpoolP384r1", 258),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP512R1, "brainpoolP512r1", 259),

                // Non-COSE metrology EC prime curves (SPKI-DER only)
                SpecOf(X9ObjectIdentifiers.       Prime192v1,      "secp192r1",       null),
                SpecOf(SecObjectIdentifiers.      SecP192k1,       "secp192k1",       null),
                SpecOf(SecObjectIdentifiers.      SecP224r1,       "secp224r1",       null),
                SpecOf(SecObjectIdentifiers.      SecP224k1,       "secp224k1",       null),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP256T1, "brainpoolP256t1", null),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP320T1, "brainpoolP320t1", null),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP384T1, "brainpoolP384t1", null),
                SpecOf(TeleTrusTObjectIdentifiers.BrainpoolP512T1, "brainpoolP512t1", null)
            }.ToDictionary(spec => spec.OID.Id, StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<Int32, SupportedECSpec> SupportedECCurvesByCOSEId =
            SupportedECCurvesByOID.Values.
                Where(spec => spec.COSECurveId.HasValue).
                ToDictionary(spec => spec.COSECurveId!.Value);

        private static readonly IReadOnlyDictionary<String, (String Name, Int32 COSEAlgId, Int32 PublicKeyBytes, DerObjectIdentifier OID)> SupportedMLDSAByOID =
            new (String Name, Int32 COSEAlgId, Int32 PublicKeyBytes, DerObjectIdentifier OID)[] {
                ("ML-DSA-44", -48, 1312, NistObjectIdentifiers.id_ml_dsa_44),
                ("ML-DSA-65", -49, 1952, NistObjectIdentifiers.id_ml_dsa_65),
                ("ML-DSA-87", -50, 2592, NistObjectIdentifiers.id_ml_dsa_87)
            }.ToDictionary(entry => entry.OID.Id, StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<Int32, (String Name, Int32 COSEAlgId, Int32 PublicKeyBytes, DerObjectIdentifier OID)> SupportedMLDSAByCOSEId =
            SupportedMLDSAByOID.Values.ToDictionary(entry => entry.COSEAlgId);

        /// <summary>
        /// The most certificates a certificateChain may hold (SPECIFICATION.md 14.1).
        /// </summary>
        public const Int32 MaxCertificateChainLength = 4;

        /// <summary>
        /// The smallest modulus, in bits, of an RSA key signing a certificate of a certificateChain (SPECIFICATION.md 14.1).
        /// </summary>
        public const Int32 MinRSAModulusBits = 2048;

        /// <summary>
        /// The algorithm of an RSA key signing a certificate, as named in the accepted certificate algorithms.
        /// </summary>
        public const String RSA = "RSA";

        /// <summary>
        /// The algorithms of the keys that may sign a certificate of a certificateChain, unless the verifier names others
        /// (SPECIFICATION.md 14.1): no metrology curves, no secp256k1 and no brainpool curves other than P256r1, P384r1 and
        /// P512r1 for CA keys; RSA keys of at least <see cref="MinRSAModulusBits"/> bits.
        /// </summary>
        public static readonly ImmutableArray<String> DefaultAcceptedCertificateAlgorithms = [
            "ECDSA-secp256r1",       "ECDSA-secp384r1",       "ECDSA-secp521r1",
            "ECDSA-brainpoolP256r1", "ECDSA-brainpoolP384r1", "ECDSA-brainpoolP512r1",
            "EdDSA-Ed25519",         "EdDSA-Ed448",
            "ML-DSA-44",             "ML-DSA-65",             "ML-DSA-87",
            RSA
        ];

        /// <summary>
        /// The extensions a verifier evaluates or may ignore safely, and so the only ones a certificate may mark critical:
        /// basicConstraints, keyUsage, extendedKeyUsage, subjectAltName, subjectKeyIdentifier, authorityKeyIdentifier.
        /// </summary>
        private static readonly ImmutableHashSet<String> UnderstoodCriticalExtensions = [
            "2.5.29.19", "2.5.29.15", "2.5.29.37", "2.5.29.17", "2.5.29.14", "2.5.29.35"
        ];

        private const String ExtendedKeyUsageOID     = "2.5.29.37";
        private const String AnyExtendedKeyUsageOID  = "2.5.29.37.0";

        private static readonly ImmutableHashSet<String> SHA2HashOIDs = [
            NistObjectIdentifiers.IdSha256.Id, NistObjectIdentifiers.IdSha384.Id, NistObjectIdentifiers.IdSha512.Id
        ];

        /// <summary>
        /// The certificate signature algorithms of SHA-256, SHA-384 or SHA-512 (or none, for EdDSA and ML-DSA), but RSASSA-PSS,
        /// whose parameters say its hash.
        /// </summary>
        private static readonly ImmutableHashSet<String> PermittedCertificateSignatureOIDs = [
            "1.2.840.10045.4.3.2", "1.2.840.10045.4.3.3", "1.2.840.10045.4.3.4",       // ecdsa-with-SHA256/384/512
            "1.2.840.113549.1.1.11", "1.2.840.113549.1.1.12", "1.2.840.113549.1.1.13", // sha256/384/512WithRSAEncryption
            "1.3.101.112", "1.3.101.113",                                              // Ed25519, Ed448
            "2.16.840.1.101.3.4.3.17", "2.16.840.1.101.3.4.3.18", "2.16.840.1.101.3.4.3.19"  // ML-DSA-44/65/87
        ];

        private const String RSASSAPSSOID       = "1.2.840.113549.1.1.10";
        private const String RSAEncryptionOID   = "1.2.840.113549.1.1.1";

        #endregion

        #region Properties

        /// <summary>
        /// The @id as given.
        /// </summary>
        public String                  Id                        { get; }

        /// <summary>
        /// How the @id as given is derived: SHA256OfSPKI or SHA256COSEThumbprint.
        /// </summary>
        public String                  IdScheme                  { get; }

        /// <summary>
        /// The canonical key identifier as 64 lowercase hex digits: the RFC 9679 SHA-256 thumbprint for COSE-representable
        /// keys (identical across SPKIDER and COSEKey), or the SHA-256 of the canonical uncompressed DER
        /// SubjectPublicKeyInfo for non-COSE metrology curves.
        /// </summary>
        public String                  CanonicalId               { get; }

        /// <summary>
        /// The format it was given in.
        /// </summary>
        public MeasurementKeyFormat    SourceFormat              { get; }

        /// <summary>
        /// The canonical COSE key where COSE represents the curve or algorithm; null for non-COSE metrology curves.
        /// </summary>
        public COSEKey?                Key                       { get; }

        /// <summary>
        /// The normalized key material: Base64 of deterministic CBOR COSE_Key, or Base64 of canonical uncompressed DER SubjectPublicKeyInfo.
        /// </summary>
        public String                  Value                     { get; }

        /// <summary>
        /// The encodings of Value: ["COSE_Key", "CBOR", "base64"] or ["SubjectPublicKeyInfo", "DER", "base64"].
        /// </summary>
        public ImmutableArray<String>  Encodings                 { get; }

        /// <summary>
        /// The canonical algorithm identifier, e.g. "ECDSA-secp256r1", "ECDSA-secp192r1", "ECDSA-brainpoolP256r1", "EdDSA-Ed25519" or "ML-DSA-65".
        /// </summary>
        public String                  Algorithm                 { get; }

        /// <summary>
        /// The verified DER X.509 certificate chain of the key as canonical Base64 strings, end-entity certificate first; empty when absent.
        /// </summary>
        public ImmutableArray<String>  CertificateChain          { get; }

        /// <summary>
        /// The lowercase hex SHA-256 thumbprints of each DER X.509 certificate in <see cref="CertificateChain"/>; empty when absent.
        /// </summary>
        public ImmutableArray<String>  CertificateThumbprints    { get; }

        /// <summary>
        /// The latest NotBefore timestamp across <see cref="CertificateChain"/>, if a chain is present.
        /// </summary>
        public DateTimeOffset?         CertificateNotBefore      { get; }

        /// <summary>
        /// The earliest NotAfter timestamp across <see cref="CertificateChain"/> (and any matched external trust anchor), if present.
        /// </summary>
        public DateTimeOffset?         CertificateNotAfter       { get; }

        #endregion

        #region (private) Constructor(s)

        private VerifiedMeasurementPublicKey(String                  Id,
                                             String                  IdScheme,
                                             String                  CanonicalId,
                                             MeasurementKeyFormat    SourceFormat,
                                             COSEKey?                Key,
                                             String                  Value,
                                             ImmutableArray<String>  Encodings,
                                             String                  Algorithm,
                                             ImmutableArray<String>  CertificateChain,
                                             ImmutableArray<String>  CertificateThumbprints,
                                             DateTimeOffset?         CertificateNotBefore,
                                             DateTimeOffset?         CertificateNotAfter)
        {

            this.Id                      = Id;
            this.IdScheme                = IdScheme;
            this.CanonicalId             = CanonicalId;
            this.SourceFormat            = SourceFormat;
            this.Key                     = Key;
            this.Value                   = Value;
            this.Encodings               = Encodings;
            this.Algorithm               = Algorithm;
            this.CertificateChain        = CertificateChain;
            this.CertificateThumbprints  = CertificateThumbprints;
            this.CertificateNotBefore    = CertificateNotBefore;
            this.CertificateNotAfter     = CertificateNotAfter;

        }

        #endregion


        #region (static) TryParse(JSON, Format, out Key, out Problem, out ErrorResponse, At = null, TrustedCertificates = null, RequireCertificateChain = false)

        /// <summary>
        /// Try to read and normalize the given public key of an energy meter or charging station,
        /// { "@id", "key", "certificateChain"? }, in the given explicit format (SPECIFICATION.md, section 14.1).
        /// </summary>
        /// <param name="JSON">The public key JSON object.</param>
        /// <param name="Format">The explicit format it is given in.</param>
        /// <param name="Key">The verified and normalized measurement public key.</param>
        /// <param name="Problem">Why parsing or validation failed.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When X.509 certificate validity periods must hold, if checked.</param>
        /// <param name="TrustedCertificates">Optional caller-pinned trusted CA / root certificates (canonical Base64 DER X.509).</param>
        /// <param name="RequireCertificateChain">Whether an X.509 certificateChain is required even without external CA pins.</param>
        /// <param name="AcceptedCertificateAlgorithms">The algorithms of the keys that may sign a certificate of the chain;
        /// <see cref="DefaultAcceptedCertificateAlgorithms"/> unless given.</param>
        public static Boolean TryParse(JToken?                                                 JSON,
                                       MeasurementKeyFormat                                    Format,
                                       [NotNullWhen(true)]  out VerifiedMeasurementPublicKey?  Key,
                                       [NotNullWhen(false)] out MeasurementKeyProblem?         Problem,
                                       [NotNullWhen(false)] out String?                        ErrorResponse,
                                       DateTimeOffset?                                         At                        = null,
                                       IEnumerable<String>?                                    TrustedCertificates       = null,
                                       Boolean                                                 RequireCertificateChain   = false,
                                       IEnumerable<String>?                                    AcceptedCertificateAlgorithms = null)
        {

            Key = null;

            if (JSON is not JObject json                                                  ||
                json[MeasurementPublicKey.PropertyKeys.Id]?.Type  != JTokenType.String    ||
                json[MeasurementPublicKey.PropertyKeys.Key]?.Type != JTokenType.String)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "A measurement public key is a JSON object with an @id and a key!";
                return false;
            }

            var id       = json[MeasurementPublicKey.PropertyKeys.Id]!.Value<String>()!;
            var keyText  = json[MeasurementPublicKey.PropertyKeys.Key]!.Value<String>()!;

            if (!TryDecodeCanonicalBase64(keyText, out var bytes))
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "The key of a measurement public key must be canonical Base64!";
                return false;
            }

            String                  idScheme;
            String                  canonicalId;
            COSEKey?                coseKey     = null;
            String                  normalizedValue;
            ImmutableArray<String>  encodings;
            String                  algorithmName;

            try
            {

                if (Format == MeasurementKeyFormat.SPKIDER)
                {

                    if (!TryParseSPKIBytes(bytes,
                                           out coseKey,
                                           out canonicalId,
                                           out normalizedValue,
                                           out encodings,
                                           out algorithmName,
                                           out Problem,
                                           out ErrorResponse))
                    {
                        return false;
                    }

                    if (id != Convert.ToHexStringLower(SHA256.HashData(bytes)))
                    {
                        Problem        = MeasurementKeyProblem.InvalidKey;
                        ErrorResponse  = "The SHA-256 of the measurement SubjectPublicKeyInfo does not match its @id!";
                        return false;
                    }

                    idScheme = SHA256OfSPKI;

                }

                else
                {

                    if (!COSEKey.TryParse(bytes, out var parsedCOSE, out var coseError))
                    {
                        Problem        = MeasurementKeyProblem.InvalidKey;
                        ErrorResponse  = $"The measurement COSE key is invalid: {coseError}";
                        return false;
                    }

                    if (parsedCOSE.IsPrivate)
                    {
                        Problem        = MeasurementKeyProblem.UnsupportedKey;
                        ErrorResponse  = "A public COSE measurement key without private parts is required!";
                        return false;
                    }

                    if (parsedCOSE.KeyType == COSEKeyType.EC2)
                    {

                        if (!parsedCOSE.Curve.HasValue ||
                            !SupportedECCurvesByCOSEId.TryGetValue(parsedCOSE.Curve.Value.Value, out var spec) ||
                            parsedCOSE.X?.Length != spec.FieldSize ||
                            parsedCOSE.Y?.Length != spec.FieldSize)
                        {
                            Problem        = MeasurementKeyProblem.UnsupportedKey;
                            ErrorResponse  = "Unsupported or malformed EC2 COSE measurement key curve or coordinate width!";
                            return false;
                        }

                        if (!TryDecodeECPoint(spec, [ 0x04, .. parsedCOSE.X, .. parsedCOSE.Y ], out var x, out var y))
                        {
                            Problem        = MeasurementKeyProblem.InvalidKey;
                            ErrorResponse  = $"The measurement point is not on {spec.CurveName}!";
                            return false;
                        }

                        coseKey        = new COSEKey(COSEKeyType.EC2, Curve: new COSECurve(spec.COSECurveId!.Value), X: x, Y: y);
                        algorithmName  = spec.Algorithm;

                    }

                    else if (parsedCOSE.KeyType == COSEKeyType.OKP)
                    {

                        if (!parsedCOSE.Curve.HasValue || parsedCOSE.Y is not null || parsedCOSE.X is null)
                        {
                            Problem        = MeasurementKeyProblem.UnsupportedKey;
                            ErrorResponse  = "Unsupported or malformed OKP COSE measurement key!";
                            return false;
                        }

                        var curveId = parsedCOSE.Curve.Value.Value;
                        if (curveId != 6 && curveId != 7)
                        {
                            Problem        = MeasurementKeyProblem.UnsupportedKey;
                            ErrorResponse  = "Only Ed25519 and Ed448 OKP COSE measurement keys are supported!";
                            return false;
                        }

                        var expectedLength = curveId == 6 ? 32 : 57;
                        var oid            = curveId == 6 ? EdECObjectIdentifiers.id_Ed25519 : EdECObjectIdentifiers.id_Ed448;

                        if (parsedCOSE.X.Length != expectedLength)
                        {
                            Problem        = MeasurementKeyProblem.UnsupportedKey;
                            ErrorResponse  = $"Invalid {parsedCOSE.Curve.Value.Name} COSE public key length!";
                            return false;
                        }

                        if (!IsValidEdwardsKey(oid, parsedCOSE.X))
                        {
                            Problem        = MeasurementKeyProblem.InvalidKey;
                            ErrorResponse  = $"The measurement key is not a valid {parsedCOSE.Curve.Value.Name} public key!";
                            return false;
                        }

                        coseKey        = new COSEKey(COSEKeyType.OKP, Curve: parsedCOSE.Curve.Value, X: [.. parsedCOSE.X]);
                        algorithmName  = curveId == 6 ? "EdDSA-Ed25519" : "EdDSA-Ed448";

                    }

                    else if (parsedCOSE.KeyType == COSEKeyType.AKP)
                    {

                        if (!parsedCOSE.Algorithm.HasValue ||
                            !SupportedMLDSAByCOSEId.TryGetValue(parsedCOSE.Algorithm.Value.Value, out var mldsa) ||
                            parsedCOSE.Pub is null ||
                            parsedCOSE.Pub.Length != mldsa.PublicKeyBytes)
                        {
                            Problem        = MeasurementKeyProblem.UnsupportedKey;
                            ErrorResponse  = "Only public ML-DSA-44, ML-DSA-65 and ML-DSA-87 AKP COSE measurement keys are supported!";
                            return false;
                        }

                        coseKey        = new COSEKey(COSEKeyType.AKP, Algorithm: new COSEAlgorithm(mldsa.COSEAlgId), Pub: [.. parsedCOSE.Pub]);
                        algorithmName  = mldsa.Name;

                    }

                    else
                    {
                        Problem        = MeasurementKeyProblem.UnsupportedKey;
                        ErrorResponse  = $"Unsupported COSE measurement key type '{parsedCOSE.KeyType}'!";
                        return false;
                    }

                    if (!parsedCOSE.ToByteArray(CBORWriterOptions.Canonical).AsSpan().SequenceEqual(bytes) ||
                        id != Convert.ToHexStringLower(coseKey.Thumbprint()))
                    {
                        Problem        = MeasurementKeyProblem.InvalidKey;
                        ErrorResponse  = "The COSE key must be deterministic and match its thumbprint!";
                        return false;
                    }

                    idScheme         = SHA256COSEThumbprint;
                    canonicalId      = Convert.ToHexStringLower(coseKey.Thumbprint());
                    normalizedValue  = Convert.ToBase64String(coseKey.ToByteArray(CBORWriterOptions.Canonical));
                    encodings        = COSEEncodings;

                }

            }
            catch (Exception e)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = $"Invalid measurement key: {e.Message}";
                return false;
            }

            // A declared algorithm must be the one of the key, in the names of the specification (P12).
            if (json.TryGetValue(MeasurementPublicKey.PropertyKeys.Algorithm, out var declaredAlgorithm) &&
                (declaredAlgorithm.Type != JTokenType.String || declaredAlgorithm.Value<String>() != algorithmName))
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = AlgorithmMismatch;
                return false;
            }

            try
            {
                if (!TryVerifyCertificateChain(json[MeasurementPublicKey.PropertyKeys.CertificateChain],
                                               Format,
                                               bytes,
                                               canonicalId,
                                               At,
                                               TrustedCertificates,
                                               RequireCertificateChain,
                                               AcceptedCertificateAlgorithms,
                                               out var chainBase64,
                                               out var chainThumbprints,
                                               out var certNotBefore,
                                               out var certNotAfter,
                                               out Problem,
                                               out ErrorResponse))
                {
                    return false;
                }

                Key = new VerifiedMeasurementPublicKey(id,
                                                       idScheme,
                                                       canonicalId,
                                                       Format,
                                                       coseKey,
                                                       normalizedValue,
                                                       encodings,
                                                       algorithmName,
                                                       chainBase64,
                                                       chainThumbprints,
                                                       certNotBefore,
                                                       certNotAfter);
            }
            catch (Exception e)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = $"Invalid measurement certificate chain: {e.Message}";
                return false;
            }

            Problem        = null;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region (private static) TryParseSPKIBytes(Bytes, out COSEKey, out CanonicalId, out Value, out Encodings, out Algorithm, out Problem, out ErrorResponse)

        private static Boolean TryParseSPKIBytes(Byte[]                                           Bytes,
                                                 out COSEKey?                                     COSEKey,
                                                 [NotNullWhen(true)]  out String?                 CanonicalId,
                                                 [NotNullWhen(true)]  out String?                 Value,
                                                 out ImmutableArray<String>                       Encodings,
                                                 [NotNullWhen(true)]  out String?                 Algorithm,
                                                 [NotNullWhen(false)] out MeasurementKeyProblem?  Problem,
                                                 [NotNullWhen(false)] out String?                 ErrorResponse)
        {

            COSEKey      = null;
            CanonicalId  = null;
            Value        = null;
            Encodings    = default;
            Algorithm    = null;

            Asn1Object asn1;

            try
            {
                asn1 = Asn1Object.FromByteArray(Bytes);
            }
            catch (Exception e)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = $"A measurement SubjectPublicKeyInfo must be valid DER: {e.Message}";
                return false;
            }

            if (!asn1.GetDerEncoded().AsSpan().SequenceEqual(Bytes))
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "A measurement SubjectPublicKeyInfo must be DER encoded, and nothing after it!";
                return false;
            }

            SubjectPublicKeyInfo spki;

            try
            {
                spki = SubjectPublicKeyInfo.GetInstance(asn1);
            }
            catch (Exception e)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = $"Invalid measurement SubjectPublicKeyInfo structure: {e.Message}";
                return false;
            }

            if (spki.PublicKey.PadBits != 0)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "A measurement SubjectPublicKeyInfo bit string must have zero unused pad bits!";
                return false;
            }

            var algId     = spki.Algorithm;
            var algOid    = algId.Algorithm.Id;
            var keyOctets = spki.PublicKey.GetOctets();

            // 0. Composite ML-DSA keys of RFC 10073: one key of one SubjectPublicKeyInfo, identified by the SHA-256
            //    of its DER, without a COSE form; its components are never used on their own (P8).
            if (CompositeMeasurementKeys.TryGetProfile(algOid, out var composite))
            {

                try
                {
                    Algorithm = CompositeMeasurementKeys.Check(spki, composite);
                }
                catch (Exception e)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"Invalid measurement key: {e.Message}";
                    return false;
                }

                CanonicalId    = Convert.ToHexStringLower(SHA256.HashData(Bytes));
                Value          = Convert.ToBase64String(Bytes);
                Encodings      = SPKIEncodings;
                Problem        = null;
                ErrorResponse  = null;
                return true;

            }

            // 1. Elliptic curve public keys (COSE EC2 + non-COSE metrology prime curves)
            if (algOid == X9ObjectIdentifiers.IdECPublicKey.Id)
            {

                if (algId.Parameters is null || algId.Parameters is Asn1Null)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "An EC measurement SubjectPublicKeyInfo must name an elliptic curve OID!";
                    return false;
                }

                if (algId.Parameters is not DerObjectIdentifier curveOid ||
                    !SupportedECCurvesByOID.TryGetValue(curveOid.Id, out var spec))
                {
                    Problem        = MeasurementKeyProblem.UnsupportedKey;
                    ErrorResponse  = $"Unsupported EC measurement curve '{(algId.Parameters as DerObjectIdentifier)?.Id ?? algId.Parameters.ToString()}'!";
                    return false;
                }

                if (!TryDecodeECPoint(spec, keyOctets, out var x, out var y))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"A measurement key needs a valid uncompressed or compressed {spec.CurveName} point!";
                    return false;
                }

                Algorithm = spec.Algorithm;

                if (spec.COSECurveId.HasValue)
                {
                    COSEKey      = new COSEKey(COSEKeyType.EC2, Curve: new COSECurve(spec.COSECurveId.Value), X: x, Y: y);
                    CanonicalId  = Convert.ToHexStringLower(COSEKey.Thumbprint());
                    Value        = Convert.ToBase64String(COSEKey.ToByteArray(CBORWriterOptions.Canonical));
                    Encodings    = COSEEncodings;
                }
                else
                {
                    Byte[] uncompressedPoint = [ 0x04, .. x, .. y ];
                    var canonicalSPKI = new SubjectPublicKeyInfo(new AlgorithmIdentifier(X9ObjectIdentifiers.IdECPublicKey, spec.OID),
                                                                 uncompressedPoint).GetDerEncoded();
                    CanonicalId  = Convert.ToHexStringLower(SHA256.HashData(canonicalSPKI));
                    Value        = Convert.ToBase64String(canonicalSPKI);
                    Encodings    = SPKIEncodings;
                }

                Problem        = null;
                ErrorResponse  = null;
                return true;

            }

            // 2. Edwards curves (Ed25519, Ed448)
            if (algOid == EdECObjectIdentifiers.id_Ed25519.Id || algOid == EdECObjectIdentifiers.id_Ed448.Id)
            {

                if (algId.Parameters is not null)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "An EdDSA SubjectPublicKeyInfo must omit algorithm parameters [RFC 8410]!";
                    return false;
                }

                var isEd25519      = algOid == EdECObjectIdentifiers.id_Ed25519.Id;
                var expectedLength = isEd25519 ? 32 : 57;

                if (keyOctets.Length != expectedLength || !IsValidEdwardsKey(algId.Algorithm, keyOctets))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"Invalid {(isEd25519 ? "Ed25519" : "Ed448")} measurement public key!";
                    return false;
                }

                COSEKey        = new COSEKey(COSEKeyType.OKP, Curve: new COSECurve(isEd25519 ? 6 : 7), X: keyOctets);
                CanonicalId    = Convert.ToHexStringLower(COSEKey.Thumbprint());
                Value          = Convert.ToBase64String(COSEKey.ToByteArray(CBORWriterOptions.Canonical));
                Encodings      = COSEEncodings;
                Algorithm      = isEd25519 ? "EdDSA-Ed25519" : "EdDSA-Ed448";
                Problem        = null;
                ErrorResponse  = null;
                return true;

            }

            // 3. Post-quantum ML-DSA (ML-DSA-44, ML-DSA-65, ML-DSA-87)
            if (SupportedMLDSAByOID.TryGetValue(algOid, out var mldsa))
            {

                if (algId.Parameters is not null)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "An ML-DSA SubjectPublicKeyInfo must omit algorithm parameters [RFC 9881]!";
                    return false;
                }

                if (keyOctets.Length != mldsa.PublicKeyBytes)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"Invalid {mldsa.Name} measurement public key length ({keyOctets.Length} != {mldsa.PublicKeyBytes})!";
                    return false;
                }

                try
                {
                    PublicKeyFactory.CreateKey(spki);
                }
                catch (Exception e)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"Invalid {mldsa.Name} measurement public key: {e.Message}";
                    return false;
                }

                COSEKey        = new COSEKey(COSEKeyType.AKP, Algorithm: new COSEAlgorithm(mldsa.COSEAlgId), Pub: keyOctets);
                CanonicalId    = Convert.ToHexStringLower(COSEKey.Thumbprint());
                Value          = Convert.ToBase64String(COSEKey.ToByteArray(CBORWriterOptions.Canonical));
                Encodings      = COSEEncodings;
                Algorithm      = mldsa.Name;
                Problem        = null;
                ErrorResponse  = null;
                return true;

            }

            Problem        = MeasurementKeyProblem.UnsupportedKey;
            ErrorResponse  = $"Unsupported measurement public key algorithm '{algOid}'!";
            return false;

        }

        #endregion

        #region (private static) TryVerifyCertificateChain(...)

        private static Boolean TryVerifyCertificateChain(JToken?                                          ChainToken,
                                                         MeasurementKeyFormat                             Format,
                                                         Byte[]                                           KeyBytes,
                                                         String                                           CanonicalKeyId,
                                                         DateTimeOffset?                                  At,
                                                         IEnumerable<String>?                             TrustedCertificates,
                                                         Boolean                                          RequireCertificateChain,
                                                         IEnumerable<String>?                             AcceptedCertificateAlgorithms,
                                                         out ImmutableArray<String>                       ChainBase64,
                                                         out ImmutableArray<String>                       ChainThumbprints,
                                                         out DateTimeOffset?                              CertNotBefore,
                                                         out DateTimeOffset?                              CertNotAfter,
                                                         [NotNullWhen(false)] out MeasurementKeyProblem?  Problem,
                                                         [NotNullWhen(false)] out String?                 ErrorResponse)
        {

            ChainBase64       = [];
            ChainThumbprints  = [];
            CertNotBefore     = null;
            CertNotAfter      = null;

            List<(X509Certificate Cert, Byte[] Raw)>? anchors = null;

            if (TrustedCertificates is not null)
            {

                anchors = [];
                var anchorParser = new X509CertificateParser();

                foreach (var anchorText in TrustedCertificates)
                {

                    if (!TryDecodeCanonicalBase64(anchorText, out var anchorBytes))
                    {
                        Problem        = MeasurementKeyProblem.UntrustedCertificate;
                        ErrorResponse  = "A caller-trusted CA certificate must be canonical Base64!";
                        return false;
                    }

                    // Read before the parser, which would refuse a repeated extension in words of its own.
                    if (!TryReadExtensions(anchorBytes, "A caller-trusted CA certificate", out _, out var repeatedError))
                    {
                        Problem        = MeasurementKeyProblem.UntrustedCertificate;
                        ErrorResponse  = repeatedError;
                        return false;
                    }

                    try
                    {
                        var parsedAnchor = anchorParser.ReadCertificate(anchorBytes);
                        if (parsedAnchor is null || !parsedAnchor.GetEncoded().AsSpan().SequenceEqual(anchorBytes))
                        {
                            Problem        = MeasurementKeyProblem.UntrustedCertificate;
                            ErrorResponse  = "A caller-trusted CA certificate must be a single DER-encoded X.509 certificate!";
                            return false;
                        }
                        anchors.Add((parsedAnchor, anchorBytes));
                    }
                    catch (Exception e)
                    {
                        Problem        = MeasurementKeyProblem.UntrustedCertificate;
                        ErrorResponse  = $"Invalid caller-trusted CA certificate: {e.Message}";
                        return false;
                    }

                }

                if (anchors.Count == 0)
                {
                    Problem        = MeasurementKeyProblem.UntrustedCertificate;
                    ErrorResponse  = "Caller-trusted CA certificates must not be empty when supplied!";
                    return false;
                }

            }

            if (ChainToken is null)
            {

                if (RequireCertificateChain || anchors is not null)
                {
                    Problem        = MeasurementKeyProblem.UntrustedCertificate;
                    ErrorResponse  = "The measurement public key supplies no X.509 certificateChain!";
                    return false;
                }

                Problem        = null;
                ErrorResponse  = null;
                return true;

            }

            if (ChainToken is not JArray chainArray || chainArray.Count == 0)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "The certificateChain of a measurement public key must be a non-empty JSON array!";
                return false;
            }

            if (chainArray.Count > MaxCertificateChainLength)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = $"The certificateChain of a measurement public key must not hold more than {MaxCertificateChainLength} certificates!";
                return false;
            }

            var accepted     = AcceptedCertificateAlgorithms?.ToHashSet(StringComparer.Ordinal) ??
                               DefaultAcceptedCertificateAlgorithms.ToHashSet(StringComparer.Ordinal);

            var parser       = new X509CertificateParser();
            var certificates = new List<(X509Certificate Cert, Byte[] Raw, String Base64, String Thumbprint, Boolean IsCA, Int32 PathLength)>(chainArray.Count);

            for (var i = 0; i < chainArray.Count; i++)
            {

                if (chainArray[i]?.Type != JTokenType.String ||
                    !TryDecodeCanonicalBase64(chainArray[i]!.Value<String>()!, out var certBytes))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {i + 1} of the measurement public key must be canonical Base64!";
                    return false;
                }

                var label = $"The certificate {i + 1} of the measurement public key";

                if (!TryReadExtensions(certBytes, label, out var extensions, out var extensionError))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = extensionError;
                    return false;
                }

                X509Certificate? cert;

                try
                {
                    cert = parser.ReadCertificate(certBytes);
                }
                catch (Exception e)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {i + 1} of the measurement public key is invalid: {e.Message}";
                    return false;
                }

                if (cert is null || !cert.GetEncoded().AsSpan().SequenceEqual(certBytes))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {i + 1} of the measurement public key must be DER encoded!";
                    return false;
                }

                if (!TryReadBasicConstraints(certBytes, label, out var certIsCA, out var certPathLength, out var bcError))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = bcError;
                    return false;
                }

                var structureError = StructureProblemOf(cert, extensions, label);
                if (structureError is not null)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = structureError;
                    return false;
                }

                var thumbprint = Convert.ToHexStringLower(SHA256.HashData(certBytes));
                if (certificates.Any(item => item.Thumbprint == thumbprint))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"{label} appears more than once in its certificateChain!";
                    return false;
                }

                if (i == 0 && extensions.Any(extension => extension.OID == ExtendedKeyUsageOID && extension.Critical) &&
                    !HasAnyExtendedKeyUsage(cert))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "The critical extendedKeyUsage of the end-entity measurement certificate must allow anyExtendedKeyUsage!";
                    return false;
                }

                certificates.Add((cert, certBytes, chainArray[i]!.Value<String>()!, thumbprint, certIsCA, certPathLength));

            }

            // 1. End-entity certificate public key binding and keyUsage
            var leaf     = certificates[0].Cert;
            var leafSPKI = leaf.SubjectPublicKeyInfo.GetDerEncoded();

            if (Format == MeasurementKeyFormat.SPKIDER)
            {
                if (!leafSPKI.AsSpan().SequenceEqual(KeyBytes))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "The first certificate of a measurement public key must be the one of the key!";
                    return false;
                }
            }
            else
            {
                if (!TryParseSPKIBytes(leafSPKI, out _, out var leafCanonicalId, out _, out _, out _, out _, out _) ||
                    leafCanonicalId != CanonicalKeyId)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = "The first certificate of a measurement public key must be the one of the key!";
                    return false;
                }
            }

            var leafKeyUsage = leaf.GetKeyUsage();
            if (leafKeyUsage is not null && leafKeyUsage.Length > 0 && !leafKeyUsage[0])
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "The end-entity measurement certificate does not allow digital signatures!";
                return false;
            }

            if (certificates[0].IsCA)
            {
                Problem        = MeasurementKeyProblem.InvalidKey;
                ErrorResponse  = "The end-entity measurement certificate must not be a CA certificate!";
                return false;
            }

            // 2. Validity window of every certificate in the chain
            DateTimeOffset maxNotBefore = new DateTimeOffset(DateTime.SpecifyKind(leaf.NotBefore, DateTimeKind.Utc));
            DateTimeOffset minNotAfter  = new DateTimeOffset(DateTime.SpecifyKind(leaf.NotAfter,  DateTimeKind.Utc));

            for (var i = 0; i < certificates.Count; i++)
            {

                var cert      = certificates[i].Cert;
                var notBefore = new DateTimeOffset(DateTime.SpecifyKind(cert.NotBefore, DateTimeKind.Utc));
                var notAfter  = new DateTimeOffset(DateTime.SpecifyKind(cert.NotAfter,  DateTimeKind.Utc));

                if (notBefore > maxNotBefore) maxNotBefore = notBefore;
                if (notAfter  < minNotAfter)  minNotAfter  = notAfter;

                if (At.HasValue && (At.Value < notBefore || At.Value > notAfter))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {i + 1} of the measurement public key is not valid at {At.Value.ToISO8601()}!";
                    return false;
                }

            }

            // 3. Issuer-subject chain, CA constraints and cryptographic signature verification
            for (var i = 0; i < certificates.Count - 1; i++)
            {

                var child  = certificates[i].Cert;
                var issuer = certificates[i + 1].Cert;

                var algorithmError = SignatureAlgorithmProblemOf(child, issuer, accepted, $"The certificate {i + 1} of the measurement public key");
                if (algorithmError is not null)
                {
                    Problem        = MeasurementKeyProblem.UntrustedCertificate;
                    ErrorResponse  = algorithmError;
                    return false;
                }

                if (!certificates[i + 1].IsCA || !IsIssuedAndSignedByCA(child, issuer))
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {i + 1} of a measurement public key is not validly issued by the CA certificate {i + 2}!";
                    return false;
                }

            }

            // 3b. pathLenConstraint (RFC 5280 6.1.4): the non-self-issued intermediate CA certificates below each CA certificate
            for (var j = 1; j < certificates.Count; j++)
            {

                var pathLength = certificates[j].PathLength;
                var below      = IntermediatesBelow(certificates, j);

                if (below > pathLength)
                {
                    Problem        = MeasurementKeyProblem.InvalidKey;
                    ErrorResponse  = $"The certificate {j + 1} of the measurement public key allows {pathLength} intermediate CA certificates below it, but {below} follow!";
                    return false;
                }

            }

            // 4. Optional caller-pinned CA / root certificate anchoring (or at least 2 certificates when unanchored)
            if (anchors is null)
            {
                if (certificates.Count < 2)
                {
                    Problem        = MeasurementKeyProblem.UntrustedCertificate;
                    ErrorResponse  = "A certificateChain of one certificate has no issuing CA certificate in the chain or in trustedCertificates!";
                    return false;
                }
            }
            else
            {

                var last = certificates[^1];
                var directMatch = anchors.FirstOrDefault(anchor => anchor.Raw.AsSpan().SequenceEqual(last.Raw) &&
                                                                   IsCertificateValidAt(anchor.Cert, At));

                if (directMatch.Cert is null)
                {

                    var issuingAnchor = anchors.FirstOrDefault(anchor => IsCertificateValidAt(anchor.Cert, At) &&
                                                                         TryReadBasicConstraints(anchor.Raw, "A caller-trusted CA certificate", out var anchorIsCA, out _, out _) &&
                                                                         anchorIsCA &&
                                                                         IsIssuedAndSignedByCA(last.Cert, anchor.Cert));

                    if (issuingAnchor.Cert is null)
                    {
                        Problem        = MeasurementKeyProblem.UntrustedCertificate;
                        ErrorResponse  = "The measurement certificate chain does not terminate at a caller-trusted CA certificate!";
                        return false;
                    }

                    const String anchorLabel = "The caller-trusted CA certificate issuing the measurement certificate chain";

                    var anchorError = TryReadExtensions(issuingAnchor.Raw, anchorLabel, out var anchorExtensions, out var readError)
                                          ? StructureProblemOf(issuingAnchor.Cert, anchorExtensions, anchorLabel)
                                          : readError;

                    if (anchorError is null && !TryReadBasicConstraints(issuingAnchor.Raw, anchorLabel, out _, out var anchorPathLength, out var anchorBcError))
                        anchorError = anchorBcError;
                    else if (!TryReadBasicConstraints(issuingAnchor.Raw, anchorLabel, out _, out anchorPathLength, out _))
                        anchorPathLength = -1;

                    anchorError ??= SignatureAlgorithmProblemOf(last.Cert, issuingAnchor.Cert, accepted, $"The certificate {certificates.Count} of the measurement public key");

                    if (anchorError is null)
                    {
                        var below = IntermediatesBelow(certificates, certificates.Count);
                        if (below > anchorPathLength)
                            anchorError = $"{anchorLabel} allows {anchorPathLength} intermediate CA certificates below it, but {below} follow!";
                    }

                    if (anchorError is not null)
                    {
                        Problem        = MeasurementKeyProblem.UntrustedCertificate;
                        ErrorResponse  = anchorError;
                        return false;
                    }

                    // The external issuer bounds the chain on both sides, as the certificates of the chain do.
                    var anchorNotBefore = new DateTimeOffset(DateTime.SpecifyKind(issuingAnchor.Cert.NotBefore, DateTimeKind.Utc));
                    if (anchorNotBefore > maxNotBefore)
                        maxNotBefore = anchorNotBefore;

                    var anchorNotAfter = new DateTimeOffset(DateTime.SpecifyKind(issuingAnchor.Cert.NotAfter, DateTimeKind.Utc));
                    if (anchorNotAfter < minNotAfter)
                        minNotAfter = anchorNotAfter;

                }

            }

            ChainBase64       = [.. certificates.Select(item => item.Base64)];
            ChainThumbprints  = [.. certificates.Select(item => item.Thumbprint)];
            CertNotBefore     = maxNotBefore;
            CertNotAfter      = minNotAfter;
            Problem           = null;
            ErrorResponse     = null;
            return true;

        }

        private static Boolean IsCertificateValidAt(X509Certificate Cert, DateTimeOffset? At)
        {
            if (!At.HasValue)
                return true;
            var notBefore = new DateTimeOffset(DateTime.SpecifyKind(Cert.NotBefore, DateTimeKind.Utc));
            var notAfter  = new DateTimeOffset(DateTime.SpecifyKind(Cert.NotAfter,  DateTimeKind.Utc));
            return At.Value >= notBefore && At.Value <= notAfter;
        }

        /// <summary>
        /// The non-self-issued certificates between the end-entity certificate and the CA certificate at the given position.
        /// </summary>
        private static Int32 IntermediatesBelow(List<(X509Certificate Cert, Byte[] Raw, String Base64, String Thumbprint, Boolean IsCA, Int32 PathLength)>  Certificates,
                                                Int32                                                                                                       Position)
        {
            var count = 0;
            for (var k = 1; k < Position; k++)
                if (!Certificates[k].Cert.SubjectDN.Equivalent(Certificates[k].Cert.IssuerDN))
                    count++;
            return count;
        }

        private static Boolean HasAnyExtendedKeyUsage(X509Certificate Cert)
        {
            try
            {
                return Cert.GetExtendedKeyUsage()?.Any(usage => usage.Id == AnyExtendedKeyUsageOID) ?? false;
            }
            catch
            {
                return false;
            }
        }

        private static Boolean TryReadBasicConstraints(Byte[]                            Raw,
                                                       String                            Label,
                                                       out Boolean                       IsCA,
                                                       out Int32                         PathLength,
                                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            IsCA           = false;
            PathLength     = -1;
            ErrorResponse  = null;

            try
            {

                var tbs = Asn1Sequence.GetInstance(Asn1Sequence.GetInstance(Asn1Object.FromByteArray(Raw))[0]);

                foreach (var element in tbs)
                {

                    if (element is not Asn1TaggedObject tagged || !tagged.HasContextTag(3))
                        continue;

                    foreach (var entry in Asn1Sequence.GetInstance(tagged.GetExplicitBaseObject()))
                    {

                        var extension = Asn1Sequence.GetInstance(entry);
                        if (DerObjectIdentifier.GetInstance(extension[0]).Id != "2.5.29.19")
                            continue;

                        var octets = Asn1OctetString.GetInstance(extension[^1]).GetOctets();
                        var seq    = Asn1Sequence.GetInstance(Asn1Object.FromByteArray(octets));
                        if (!seq.GetDerEncoded().AsSpan().SequenceEqual(octets) || seq.Count > 2)
                        {
                            ErrorResponse = $"{Label} has an invalid basicConstraints extension!";
                            return false;
                        }

                        var idx = 0;
                        if (idx < seq.Count && seq[idx] is DerBoolean)
                        {

                            // SEQUENCE, length, BOOLEAN, length, value: DER writes TRUE as 0xFF, and a default (FALSE) not at all.
                            if (octets[4] != 0xFF)
                            {
                                ErrorResponse = $"{Label} has an invalid basicConstraints extension!";
                                return false;
                            }

                            IsCA = true;
                            idx++;

                        }

                        Int32? pathLen = null;
                        if (idx < seq.Count)
                        {
                            if (seq[idx] is not DerInteger pathInt || !IsCA || pathInt.Value.SignValue < 0 || pathInt.Value.BitLength > 31)
                            {
                                ErrorResponse = $"{Label} has an invalid basicConstraints extension!";
                                return false;
                            }
                            pathLen = pathInt.IntValueExact;
                            idx++;
                        }

                        if (idx != seq.Count)
                        {
                            ErrorResponse = $"{Label} has an invalid basicConstraints extension!";
                            return false;
                        }

                        PathLength = IsCA ? (pathLen ?? Int32.MaxValue) : -1;
                        return true;

                    }

                }

                return true;

            }
            catch
            {
                ErrorResponse = $"{Label} has an invalid basicConstraints extension!";
                return false;
            }

        }

        /// <summary>
        /// Read the extensions of the given DER certificate, refusing one given twice, before a parser keeps only one of them.
        /// A certificate that cannot be read is left to the parser to refuse.
        /// </summary>
        private static Boolean TryReadExtensions(Byte[]                                                  Raw,
                                                 String                                                  Label,
                                                 out List<(String OID, Boolean Critical)>                Extensions,
                                                 [NotNullWhen(false)] out String?                        ErrorResponse)
        {

            Extensions     = [];
            ErrorResponse  = null;

            List<(String OID, Boolean Critical)> read = [];

            try
            {

                var tbs = Asn1Sequence.GetInstance(Asn1Sequence.GetInstance(Asn1Object.FromByteArray(Raw))[0]);

                foreach (var element in tbs)
                {

                    if (element is not Asn1TaggedObject tagged || !tagged.HasContextTag(3))
                        continue;

                    foreach (var entry in Asn1Sequence.GetInstance(tagged.GetExplicitBaseObject()))
                    {
                        var extension = Asn1Sequence.GetInstance(entry);
                        read.Add((DerObjectIdentifier.GetInstance(extension[0]).Id,
                                  extension.Count == 3 && DerBoolean.GetInstance(extension[1]).IsTrue));
                    }

                }

            }
            catch
            {
                return true;
            }

            foreach (var group in read.GroupBy(extension => extension.OID))
            {
                if (group.Count() > 1)
                {
                    ErrorResponse = $"{Label} repeats the extension '{group.Key}'!";
                    return false;
                }
            }

            Extensions = read;
            return true;

        }

        /// <summary>
        /// Why the given certificate breaks the structural rules of SPECIFICATION.md 14.1, if it does: an X.509 v3 certificate,
        /// of one signature algorithm inside and outside its TBSCertificate, marking only understood extensions critical.
        /// </summary>
        private static String? StructureProblemOf(X509Certificate                       Cert,
                                                  List<(String OID, Boolean Critical)>  Extensions,
                                                  String                                Label)
        {

            if (Cert.Version != 3)
                return $"{Label} must be an X.509 v3 certificate!";

            if (!Cert.CertificateStructure.SignatureAlgorithm.Equals(Cert.CertificateStructure.TbsCertificate.Signature))
                return $"{Label} names another signature algorithm inside its TBSCertificate than outside!";

            foreach (var (oid, critical) in Extensions)
                if (critical && !UnderstoodCriticalExtensions.Contains(oid))
                    return $"{Label} marks the extension '{oid}' critical, which a verifier does not evaluate!";

            return null;

        }

        /// <summary>
        /// Why the signature of the given certificate by the given issuer breaks the algorithm rules of SPECIFICATION.md 14.1,
        /// if it does: a hash of SHA-256, SHA-384 or SHA-512 (or none, for EdDSA and ML-DSA), by a key of an accepted algorithm,
        /// an RSA key of at least <see cref="MinRSAModulusBits"/> bits.
        /// </summary>
        private static String? SignatureAlgorithmProblemOf(X509Certificate       Child,
                                                           X509Certificate       Issuer,
                                                           IReadOnlySet<String>  Accepted,
                                                           String                Label)
        {

            var signatureOID = Child.SigAlgOid;

            if (signatureOID == RSASSAPSSOID)
            {
                try
                {
                    var parameters = RsassaPssParameters.GetInstance(Asn1Object.FromByteArray(Child.GetSigAlgParams()));
                    var hash       = parameters.HashAlgorithm.Algorithm.Id;
                    if (!SHA2HashOIDs.Contains(hash) ||
                        parameters.MaskGenAlgorithm.Algorithm.Id != PkcsObjectIdentifiers.IdMgf1.Id ||
                        AlgorithmIdentifier.GetInstance(parameters.MaskGenAlgorithm.Parameters).Algorithm.Id != hash)
                        return $"{Label} is signed with RSASSA-PSS of a hash other than SHA-256, SHA-384 or SHA-512!";
                }
                catch
                {
                    return $"{Label} is signed with RSASSA-PSS of a hash other than SHA-256, SHA-384 or SHA-512!";
                }
            }
            else if (!PermittedCertificateSignatureOIDs.Contains(signatureOID))
                return $"{Label} is signed with the signature algorithm '{signatureOID}', which is not permitted!";

            String? keyAlgorithm = null;
            var     keyOID       = Issuer.SubjectPublicKeyInfo.Algorithm.Algorithm.Id;

            if (keyOID == RSAEncryptionOID || keyOID == RSASSAPSSOID)
            {

                keyAlgorithm = RSA;

                var bits = Issuer.GetPublicKey() is RsaKeyParameters rsaKey ? rsaKey.Modulus.BitLength : 0;
                if (bits < MinRSAModulusBits)
                    return $"{Label} is signed by an RSA key of {bits} bits, fewer than {MinRSAModulusBits}!";

            }
            else if (TryParseSPKIBytes(Issuer.SubjectPublicKeyInfo.GetDerEncoded(), out _, out _, out _, out _, out var algorithm, out _, out _))
                keyAlgorithm = algorithm;

            if (keyAlgorithm is null || !Accepted.Contains(keyAlgorithm))
                return $"{Label} is signed by a key of the algorithm '{keyAlgorithm ?? keyOID}', which the verifier does not accept!";

            return null;

        }

        private static Boolean IsIssuedAndSignedByCA(X509Certificate Child, X509Certificate Issuer)
        {

            if (!Child.IssuerDN.Equivalent(Issuer.SubjectDN))
                return false;

            var issuerUsage = Issuer.GetKeyUsage();
            if (issuerUsage is not null && issuerUsage.Length > 5 && !issuerUsage[5])
                return false;

            try
            {
                Child.Verify(Issuer.GetPublicKey());
                return true;
            }
            catch
            {
                return false;
            }

        }

        #endregion

        #region (private static) TryDecodeECPoint / IsValidEdwardsKey / TryDecodeCanonicalBase64

        private static Boolean TryDecodeECPoint(SupportedECSpec                   Spec,
                                                Byte[]                            Encoded,
                                                [NotNullWhen(true)] out Byte[]?   X,
                                                [NotNullWhen(true)] out Byte[]?   Y)
        {

            X = Y = null;

            if (Encoded.Length == 0)
                return false;

            var prefix = Encoded[0];

            // RFC 5480 section 2.2: uncompressed (0x04) or compressed (0x02 / 0x03); hybrid (0x06 / 0x07) and infinity (0x00) refused.
            var validLength = prefix switch {
                                  0x04         => Encoded.Length == 1 + 2 * Spec.FieldSize,
                                  0x02 or 0x03 => Encoded.Length == 1 + Spec.FieldSize,
                                  _            => false
                              };

            if (!validLength)
                return false;

            try
            {

                var point = Spec.Parameters.Curve.DecodePoint(Encoded);

                if (point.IsInfinity || !point.IsValid())
                    return false;

                var uncompressed = point.Normalize().GetEncoded(false);
                if (uncompressed.Length != 1 + 2 * Spec.FieldSize || uncompressed[0] != 0x04)
                    return false;

                X = uncompressed[1..(1 + Spec.FieldSize)];
                Y = uncompressed[(1 + Spec.FieldSize)..];
                return true;

            }
            catch
            {
                return false;
            }

        }

        private static Boolean IsValidEdwardsKey(DerObjectIdentifier OID, Byte[] RawBytes)
        {
            try
            {
                PublicKeyFactory.CreateKey(new SubjectPublicKeyInfo(new AlgorithmIdentifier(OID), RawBytes));
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static Boolean TryDecodeCanonicalBase64(String?                          Text,
                                                         [NotNullWhen(true)] out Byte[]?  Bytes)
        {

            Bytes = null;

            if (String.IsNullOrEmpty(Text))
                return false;

            try
            {
                var decoded = Convert.FromBase64String(Text);
                if (decoded.Length == 0 || Convert.ToBase64String(decoded) != Text)
                    return false;
                Bytes = decoded;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }

        }

        #endregion

    }


    /// <summary>
    /// The evidence of a binding of a measurement public key to an EVSE (WWCP_POI.TS VerifiedMeterKeyBinding.evidence).
    /// </summary>
    /// <param name="RoamingNetworkId">The roaming network.</param>
    /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
    /// <param name="CommitId">The commit of the version of the proof.</param>
    /// <param name="Revision">The revision of the version of the proof.</param>
    /// <param name="TreeRoot">The root the proof leads to.</param>
    /// <param name="KeyStatementDigest">The digest of the key statement the trust context of the verifier was evaluated of.</param>
    /// <param name="VerifiedAt">When it was verified.</param>
    /// <param name="ValidUntil">Until when the observation holds at most, no lease.</param>
    /// <param name="Association">How the key is associated: VerifiedMeterKeyBinding.CurrentSnapshot or .HistoricalAttestation.</param>
    /// <param name="MeasurementTimes">Of a historical association, the time of the measurement it covers.</param>
    /// <param name="HistoricalStatementDigest">Of a historical association, the digest of the key statement of that time.</param>
    /// <param name="AttestationValidUntil">Of a historical association, until when the attestations of that time held.</param>
    public sealed record MeterKeyEvidence(RoamingNetwork_Id                 RoamingNetworkId,
                                          RoamingNetworkOperator_Id         RoamingNetworkOperatorId,
                                          RoamingNetworkCommit_Id?          CommitId,
                                          UInt64?                           Revision,
                                          ETag                              TreeRoot,
                                          String                            KeyStatementDigest,
                                          DateTimeOffset                    VerifiedAt,
                                          DateTimeOffset                    ValidUntil,
                                          String                            Association,
                                          ImmutableArray<DateTimeOffset>    MeasurementTimes            = default,
                                          String?                           HistoricalStatementDigest   = null,
                                          DateTimeOffset?                   AttestationValidUntil       = null);


    /// <summary>
    /// A measurement public key bound to an EVSE by a verified proof (SPECIFICATION.md, section 14.1; WWCP_POI.TS
    /// verifyMeterKey): of the EVSE's own meter ("evse-meter"), one of the station's energyMeters ("station-meter"), or the
    /// charging station signing measurements itself ("charging-station"), of the serial number asked for, and the one key of
    /// it asked for. A current snapshot is no evidence of when the meter was installed or its key rotated, nor a lease on
    /// local trust: a verifier verifies again for every use.
    /// </summary>
    /// <param name="EVSEId">The EVSE.</param>
    /// <param name="ChargingStationId">The charging station of the EVSE.</param>
    /// <param name="MeterId">The energy meter @id (or the charging station @id when MeterSource is ChargingStation).</param>
    /// <param name="MeterSerialNumber">Its serial number.</param>
    /// <param name="Key">The verified and normalized measurement public key.</param>
    /// <param name="Evidence">The evidence of the binding.</param>
    /// <param name="MeterSource">Which source on the proven charging station supplied the key.</param>
    /// <param name="SignatureMethods">The canonical signature methods declared by the selected meter or station.</param>
    /// <param name="SignatureMethod">The matched canonical signature method when one was requested, else null.</param>
    /// <param name="CertificateTrust">How the key's X.509 certificate chain was established: "none", "chain-verified" or "ca-anchored".</param>
    public sealed record VerifiedMeterKeyBinding(String                        EVSEId,
                                                 String                        ChargingStationId,
                                                 String                        MeterId,
                                                 String                        MeterSerialNumber,
                                                 VerifiedMeasurementPublicKey  Key,
                                                 MeterKeyEvidence              Evidence,
                                                 MeasurementKeySource          MeterSource        = MeasurementKeySource.EVSEMeter,
                                                 ImmutableArray<String>        SignatureMethods   = default,
                                                 String?                       SignatureMethod    = null,
                                                 String                        CertificateTrust   = VerifiedMeterKeyBinding.NoCertificateTrust)
    {

        /// <summary>
        /// The association of a key a current snapshot gives.
        /// </summary>
        public const String CurrentSnapshot           = "current-snapshot";

        /// <summary>
        /// The association of a key attested at the time of a measurement (HistoricalMeterEvidence).
        /// </summary>
        public const String HistoricalAttestation     = "historical-attestation";

        /// <summary>
        /// No X.509 certificateChain was present on the measurement key.
        /// </summary>
        public const String NoCertificateTrust        = "none";

        /// <summary>
        /// The X.509 certificateChain on the measurement key was structurally, cryptographically and temporally verified under RNO proof attestation.
        /// </summary>
        public const String ChainVerifiedTrust        = "chain-verified";

        /// <summary>
        /// The X.509 certificateChain on the measurement key was verified and anchored to a caller-trusted CA certificate.
        /// </summary>
        public const String CAAnchoredCertificateTrust = "ca-anchored";


        #region (static) TryVerify(TrustContext, Proof, EVSEId, MeterSerialNumber, Format, out Binding, out Problem, out ErrorResponse, ...)

        /// <summary>
        /// Verify the given proof against the given trust context, evaluated of the decisions of the app, and bind the key of
        /// the requested measurement signer ("evse-meter", "station-meter" or "charging-station") of the given EVSE: of the
        /// given serial number, of the given @id where one is given, declaring the requested signatureMethod where one is
        /// given, and exactly one key of it, with its X.509 certificateChain validated at TrustContext.EvaluatedAt (and
        /// anchored in TrustedCertificates where given, its certificates signed by keys of AcceptedCertificateAlgorithms or
        /// else DefaultAcceptedCertificateAlgorithms). No other EVSE, source or meter is looked at, nor a key tried until
        /// one verifies, nor a signing key of the CPO or the RNO taken instead.
        /// </summary>
        public static Boolean TryVerify(RoamingNetworkTrustContext                         TrustContext,
                                        RoamingNetworkProof                                Proof,
                                        String                                             EVSEId,
                                        String                                             MeterSerialNumber,
                                        MeasurementKeyFormat                               Format,
                                        [NotNullWhen(true)]  out VerifiedMeterKeyBinding?  Binding,
                                        out MeasurementKeyProblem?                         Problem,
                                        [NotNullWhen(false)] out String?                   ErrorResponse,
                                        String?                                            MeterId                   = null,
                                        String?                                            KeyId                     = null,
                                        MeasurementKeySource                               MeterSource               = MeasurementKeySource.EVSEMeter,
                                        String?                                            SignatureMethod           = null,
                                        IEnumerable<String>?                               TrustedCertificates       = null,
                                        Boolean                                            RequireCertificateChain   = false,
                                        IEnumerable<String>?                               AcceptedCertificateAlgorithms = null)
        {

            Binding  = null;
            Problem  = null;

            if (!VerifiedChargingStation.TryVerify(TrustContext, Proof, out var station, out ErrorResponse, EVSEId: EVSEId))
                return false;

            if (station.Verification.ValidUntil < TrustContext.EvaluatedAt)
            {
                ErrorResponse = "The certified-key observation is no longer current!";
                return false;
            }

            if (!Enum.IsDefined(MeterSource))
            {
                ErrorResponse = "Unsupported measurement-key source!";
                return false;
            }

            var stationId = VerifiedChargingStation.IdOf(station.ChargingStation);
            JObject signerEntity;
            String  boundMeterId;
            String  boundSerial;

            switch (MeterSource)
            {

                case MeasurementKeySource.EVSEMeter:
                {

                    if (station.EVSEs.FirstOrDefault(evse => VerifiedChargingStation.IdOf(evse) == EVSEId)?[EVSE.PropertyKeys.EnergyMeter] is not JObject meter)
                    {
                        Problem        = MeasurementKeyProblem.MissingMeter;
                        ErrorResponse  = "The selected EVSE supplies no directly associated energy meter!";
                        return false;
                    }

                    boundMeterId = VerifiedChargingStation.IdOf(meter);
                    boundSerial  = meter[EnergyMeter.PropertyKeys.SerialNumber]?.Type == JTokenType.String
                                       ? meter[EnergyMeter.PropertyKeys.SerialNumber]!.Value<String>()!
                                       : "";

                    if (boundMeterId.Length == 0 || boundSerial.Length == 0 || MeterSerialNumber.Trim().Length == 0 ||
                        !String.Equals(boundSerial, MeterSerialNumber, StringComparison.Ordinal) ||
                        (MeterId is not null && !String.Equals(boundMeterId, MeterId, StringComparison.Ordinal)))
                    {
                        Problem        = MeasurementKeyProblem.IdentityMismatch;
                        ErrorResponse  = "The signed meter identity does not match the selected EVSE meter!";
                        return false;
                    }

                    signerEntity = meter;
                    break;

                }

                case MeasurementKeySource.StationMeter:
                {

                    var stationMeters = Proof.GivenBelow(station.ChargingStation, ChargingStation.PropertyKeys.EnergyMeters).ToArray();

                    if (stationMeters.Length == 0)
                    {
                        Problem        = MeasurementKeyProblem.MissingMeter;
                        ErrorResponse  = "The charging station of the selected EVSE supplies no station energy meters!";
                        return false;
                    }

                    if (MeterSerialNumber.Trim().Length == 0)
                    {
                        Problem        = MeasurementKeyProblem.IdentityMismatch;
                        ErrorResponse  = "The signed meter identity does not match any energy meter of the charging station!";
                        return false;
                    }

                    var matchingMeters = stationMeters.Where(meter => {
                                             var id     = VerifiedChargingStation.IdOf(meter);
                                             var serial = meter[EnergyMeter.PropertyKeys.SerialNumber]?.Type == JTokenType.String
                                                              ? meter[EnergyMeter.PropertyKeys.SerialNumber]!.Value<String>()!
                                                              : "";
                                             return id.Length > 0 &&
                                                    String.Equals(serial, MeterSerialNumber, StringComparison.Ordinal) &&
                                                    (MeterId is null || String.Equals(id, MeterId, StringComparison.Ordinal));
                                         }).ToArray();

                    if (matchingMeters.Length == 0)
                    {
                        Problem        = MeasurementKeyProblem.IdentityMismatch;
                        ErrorResponse  = "The signed meter identity does not match any energy meter of the charging station!";
                        return false;
                    }

                    if (matchingMeters.Length > 1)
                    {
                        Problem        = MeasurementKeyProblem.AmbiguousKey;
                        ErrorResponse  = "Select exactly one explicitly identified station energy meter!";
                        return false;
                    }

                    signerEntity = matchingMeters[0];
                    boundMeterId = VerifiedChargingStation.IdOf(signerEntity);
                    boundSerial  = signerEntity[EnergyMeter.PropertyKeys.SerialNumber]!.Value<String>()!;
                    break;

                }

                case MeasurementKeySource.ChargingStation:
                {

                    var stationJSON        = station.ChargingStation;
                    var hasStationKeys     = stationJSON[ChargingStation.PropertyKeys.PublicKeys]       is JArray { Count: > 0 };
                    var hasStationMethods  = stationJSON[ChargingStation.PropertyKeys.SignatureMethods] is JArray { Count: > 0 };

                    if (!hasStationKeys && !hasStationMethods)
                    {
                        Problem        = MeasurementKeyProblem.MissingMeter;
                        ErrorResponse  = "The charging station of the selected EVSE supplies no station measurement keys!";
                        return false;
                    }

                    boundMeterId = stationId;
                    boundSerial  = stationJSON[ChargingStation.PropertyKeys.SerialNumber]?.Type == JTokenType.String
                                       ? stationJSON[ChargingStation.PropertyKeys.SerialNumber]!.Value<String>()!
                                       : "";

                    if (boundMeterId.Length == 0 || boundSerial.Length == 0 || MeterSerialNumber.Trim().Length == 0 ||
                        !String.Equals(boundSerial, MeterSerialNumber, StringComparison.Ordinal) ||
                        (MeterId is not null && !String.Equals(boundMeterId, MeterId, StringComparison.Ordinal)))
                    {
                        Problem        = MeasurementKeyProblem.IdentityMismatch;
                        ErrorResponse  = "The signed meter identity does not match the charging station!";
                        return false;
                    }

                    signerEntity = stationJSON;
                    break;

                }

                default:
                    ErrorResponse = "Unsupported measurement-key source!";
                    return false;

            }

            var declaredMethods = CanonicalSignatureMethodsOf(signerEntity[EnergyMeter.PropertyKeys.SignatureMethods]);
            String? matchedSignatureMethod = null;

            if (SignatureMethod is not null)
            {

                if (!POI.SignatureMethod.TryParse(SignatureMethod, out var parsedRequested))
                {
                    Problem        = MeasurementKeyProblem.UnsupportedSignatureMethod;
                    ErrorResponse  = "The requested signature method must not be empty!";
                    return false;
                }

                var requestedCanonical = parsedRequested.ToString();
                var matched            = declaredMethods.FirstOrDefault(method => String.Equals(method, requestedCanonical, StringComparison.OrdinalIgnoreCase));

                if (matched is null)
                {
                    Problem        = MeasurementKeyProblem.UnsupportedSignatureMethod;
                    ErrorResponse  = $"The selected measurement signer does not declare the requested signature method '{requestedCanonical}'!";
                    return false;
                }

                matchedSignatureMethod = matched;

            }

            var keys = (signerEntity[EnergyMeter.PropertyKeys.PublicKeys] as JArray ?? []).
                           Where(candidate => KeyId is null ||
                                              (candidate is JObject json &&
                                               json[MeasurementPublicKey.PropertyKeys.Id]?.Type == JTokenType.String &&
                                               String.Equals(json[MeasurementPublicKey.PropertyKeys.Id]!.Value<String>(), KeyId, StringComparison.Ordinal))).
                           ToArray();

            if (keys.Length != 1)
            {
                Problem        = MeasurementKeyProblem.AmbiguousKey;
                ErrorResponse  = "Select exactly one explicitly identified meter key; no trial verification across keys!";
                return false;
            }

            var trustedCertList = TrustedCertificates?.ToArray();

            if (!VerifiedMeasurementPublicKey.TryParse(keys[0],
                                                       Format,
                                                       out var key,
                                                       out Problem,
                                                       out ErrorResponse,
                                                       At:                      TrustContext.EvaluatedAt,
                                                       TrustedCertificates:     trustedCertList,
                                                       RequireCertificateChain: RequireCertificateChain,
                                                       AcceptedCertificateAlgorithms: AcceptedCertificateAlgorithms))
            {
                return false;
            }

            var validUntil = station.Verification.ValidUntil;
            if (key.CertificateNotAfter.HasValue && key.CertificateNotAfter.Value < validUntil)
                validUntil = key.CertificateNotAfter.Value;

            var certificateTrust = key.CertificateChain.IsEmpty
                                       ? NoCertificateTrust
                                       : trustedCertList is not null
                                             ? CAAnchoredCertificateTrust
                                             : ChainVerifiedTrust;

            Binding = new VerifiedMeterKeyBinding(EVSEId,
                                                  stationId,
                                                  boundMeterId,
                                                  boundSerial,
                                                  key,
                                                  new MeterKeyEvidence(TrustContext.RoamingNetworkId,
                                                                       TrustContext.RoamingNetworkOperatorId,
                                                                       station.CommitId,
                                                                       station.Revision,
                                                                       station.Verification.ETag,
                                                                       TrustContext.KeyStatementDigest,
                                                                       station.Verification.VerifiedAt,
                                                                       validUntil,
                                                                       CurrentSnapshot),
                                                  MeterSource,
                                                  declaredMethods,
                                                  matchedSignatureMethod,
                                                  certificateTrust);

            return true;

        }

        private static ImmutableArray<String> CanonicalSignatureMethodsOf(JToken? Token)
        {

            if (Token is not JArray array || array.Count == 0)
                return [];

            var methods = new List<String>(array.Count);

            foreach (var item in array)
            {
                if (item?.Type == JTokenType.String &&
                    POI.SignatureMethod.TryParse(item.Value<String>()!, out var parsed) &&
                    !methods.Any(existing => String.Equals(existing, parsed.ToString(), StringComparison.OrdinalIgnoreCase)))
                {
                    methods.Add(parsed.ToString());
                }
            }

            methods.Sort(StringComparer.Ordinal);
            return [.. methods];

        }

        #endregion

    }

}

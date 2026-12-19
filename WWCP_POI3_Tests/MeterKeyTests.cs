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

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.EdEC;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.TeleTrust;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// Measurement keys bound to an EVSE by a proof verified against a trust context, as WWCP_POI.TS 0.2.0 binds them
    /// (tests/measurementKeys.test.ts), of its vector meter-session.json: the same keys, @ids and freshness.
    /// </summary>
    [TestFixture]
    public class MeterKeyTests
    {

        #region Data

        private const String EVSEId  = "DE*POI*E1*1";
        private const String Serial  = "CHARGY-POI-METER-001";

        private static readonly DateTimeOffset GeneratedAt = DateTimeOffset.Parse("2026-11-01T00:16:21.000Z");

        private JObject                     raw        = null!;
        private RoamingNetworkTrustAnchor   anchor     = null!;
        private RoamingNetworkKeyStatement  statement  = null!;
        private RoamingNetworkTrustContext  context    = null!;
        private RoamingNetworkProof         proof      = null!;

        #endregion

        [SetUp]
        public void SetUp()
        {

            raw        = TSVectors.Read("meter-session");

            var evidence   = (JObject) raw["poiEvidence"]!;
            var bootstrap  = (JObject) evidence["bootstrap"]!;

            anchor     = TSVectors.TrustAnchorOf(bootstrap);
            statement  = TSVectors.KeyStatementOf(bootstrap);
            context    = TSVectors.ContextOf(anchor, statement, GeneratedAt);
            proof      = TSVectors.ProofOf(evidence["chargingStationProof"]!);

        }


        #region Binds_the_meter_key_as_WWCP_POI_TS_does()

        /// <summary>
        /// The meter of the EVSE and its one key, with the @ids, the canonical COSE key, the commit and the conservative
        /// freshness WWCP_POI.TS gives of the same vector.
        /// </summary>
        [Test]
        public void Binds_the_meter_key_as_WWCP_POI_TS_does()
        {

            Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var binding, out var problem, out var error),  Is.True, error);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(problem,                                     Is.Null);
                Assert.That(binding!.ChargingStationId,                  Is.EqualTo("DE*POI*S1"));
                Assert.That(binding.MeterId,                             Is.EqualTo("DE*POI*M1"));
                Assert.That(binding.MeterSerialNumber,                   Is.EqualTo(Serial));

                Assert.That(binding.Key.Id,                              Is.EqualTo("0cfefc81f7537db1d2b85ae423bfa45835e664d6f4e77021f6adbc5b83c7e89c"));
                Assert.That(binding.Key.IdScheme,                        Is.EqualTo(VerifiedMeasurementPublicKey.SHA256OfSPKI));
                Assert.That(binding.Key.CanonicalId,                     Is.EqualTo("6a6bd5873a23a0eeb02d986504b6705df8584533e0135da9df52f790276efee7"));
                Assert.That(binding.Key.Value,                           Is.EqualTo("pAECIAEhWCDeP/XCjxLXmwJz5gARNJkoWgvLHbsxwy/xYYdgtY+LAiJYIH9FfvNaN7xI4M2W7YBnYNDOQoGOBNbaM/RMymcFXoEd"));
                Assert.That(binding.Key.Algorithm,                       Is.EqualTo("ECDSA-secp256r1"));

                Assert.That(binding.Evidence.Association,                Is.EqualTo(VerifiedMeterKeyBinding.CurrentSnapshot));
                Assert.That(binding.Evidence.CommitId.ToString(),        Is.EqualTo("7d3186d7ab4e17b44761f20cabe455873a59984350d6a41d8002d4ce7bfa2ad1"));
                Assert.That(binding.Evidence.Revision,                   Is.EqualTo(1));
                Assert.That(binding.Evidence.TreeRoot.ToString(),        Is.EqualTo("effectiveTree:sha256:hex:02474f54f5e5c322aae9b5af7c63a94c89dd4b35d055aea89d1fe69d5603855d"));
                Assert.That(binding.Evidence.KeyStatementDigest,         Is.EqualTo("f6ca6f926bf309ccb0a97982f28b788237f1cd669dc702805c3776365ff775d8"));
                Assert.That(binding.Evidence.VerifiedAt,                 Is.EqualTo(GeneratedAt));
                Assert.That(binding.Evidence.ValidUntil,                 Is.EqualTo(DateTimeOffset.Parse("2026-11-01T23:16:21.000Z")), "of the attestations, before the key statement");
                Assert.That(binding.Evidence.ValidUntil,                 Is.LessThan(context.ValidUntil));

            }

        }

        #endregion

        #region A_short_lived_certified_signing_key_caps_the_observation()

        /// <summary>
        /// A certified signing key ending a second later caps the observation, though its root attestation lasts longer.
        /// </summary>
        [Test]
        public void A_short_lived_certified_signing_key_caps_the_observation()
        {

            var changed      = (JObject) raw["poiEvidence"]!["chargingStationProof"]!.DeepClone();
            var certificate  = (JObject) changed["roamingNetwork"]!["operator"]!["signingKeyCertificates"]![0]!;

            certificate["signingKey"]!["notAfter"] = GeneratedAt.AddSeconds(1).ToISO8601();

            Assert.That(RoamingNetworkSigningKeyCertificate.TryParse(certificate, out var parsedCertificate, out var error),  Is.True, error);
            certificate["value"] = TSVectors.Sign(41, parsedCertificate!.GetSigningBytes());

            Assert.That(TSVectors.ProofOf(changed).TryCalculateETag(out var root, out error),  Is.True, error);

            var commitId = Convert.ToHexStringLower(SHA256.HashData(root.Digest.AsSpan()));
            changed["commitId"]  = commitId;
            changed["revision"]  = 2;

            var index = 0;
            foreach (var attestation in changed["attestations"]!.Cast<JObject>())
            {
                attestation["eTag"]      = root.ToJSON();
                attestation["commitId"]  = commitId;
                attestation["revision"]  = 2;
                Assert.That(RoamingNetworkAttestation.TryParse(attestation, out var parsed, out error),  Is.True, error);
                attestation["value"]     = TSVectors.Sign(index++ == 0 ? (Byte) 42 : (Byte) 44, parsed!.GetSigningBytes());
            }

            Assert.That(VerifiedMeterKeyBinding.TryVerify(context, TSVectors.ProofOf(changed), EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var binding, out _, out error),  Is.True, error);
            Assert.That(binding!.Evidence.ValidUntil,  Is.EqualTo(GeneratedAt.AddSeconds(1)));

        }

        #endregion

        #region Never_looks_for_another_EVSE_meter_or_key()

        /// <summary>
        /// Another EVSE, serial number, meter or key is refused, never searched for until a signature happens to work.
        /// </summary>
        [Test]
        public void Never_looks_for_another_EVSE_meter_or_key()
        {

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, "FOREIGN", Serial,    MeasurementKeyFormat.SPKIDER, out _, out _,           out _),                    Is.False);

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId,    "FOREIGN", MeasurementKeyFormat.SPKIDER, out _, out var problem, out var error),          Is.False);
                Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.IdentityMismatch));
                Assert.That(error,    Does.Contain("identity"));

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId,    Serial,    MeasurementKeyFormat.SPKIDER, out _, out problem,     out error, MeterId: "FOREIGN"),  Is.False);
                Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.IdentityMismatch));

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId,    Serial,    MeasurementKeyFormat.SPKIDER, out _, out problem,     out error, KeyId:   "FOREIGN"),  Is.False);
                Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.AmbiguousKey));
                Assert.That(error,    Does.Contain("exactly one"));

            }

        }

        #endregion

        #region SPKI_and_COSE_agree_on_the_canonical_identity()

        /// <summary>
        /// The canonical identity of a key is the same given as a SubjectPublicKeyInfo or as a COSE key, the @id schemes not.
        /// </summary>
        [Test]
        public void SPKI_and_COSE_agree_on_the_canonical_identity()
        {

            Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var binding, out _, out var error),  Is.True, error);

            var cose = new JObject(new JProperty("@id", binding!.Key.CanonicalId),
                                   new JProperty("key", binding.Key.Value));

            Assert.That(VerifiedMeasurementPublicKey.TryParse(cose, MeasurementKeyFormat.COSEKey, out var other, out _, out error),  Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(other!.CanonicalId,  Is.EqualTo(binding.Key.CanonicalId));
                Assert.That(other.IdScheme,      Is.EqualTo(VerifiedMeasurementPublicKey.SHA256COSEThumbprint));
                Assert.That(other.Value,         Is.EqualTo(binding.Key.Value));
                Assert.That(other.Id,            Is.Not.EqualTo(binding.Key.Id));
            }

        }

        #endregion

        #region Refuses_substituted_material()

        /// <summary>
        /// Another @id, the material in the other format, and a SubjectPublicKeyInfo with a byte after it are refused.
        /// </summary>
        [Test]
        public void Refuses_substituted_material()
        {

            Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var binding, out _, out var error),  Is.True, error);

            var spki = raw["publicKey"]!.Value<String>()!;

            JObject Key(String Id, String Key) => new (new JProperty("@id", Id), new JProperty("key", Key));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedMeasurementPublicKey.TryParse(Key(String.Concat(Enumerable.Repeat("ff", 32)), spki), MeasurementKeyFormat.SPKIDER, out _, out var problem, out error),  Is.False);
                Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.InvalidKey));
                Assert.That(error,    Does.Contain("SHA-256"));

                Assert.That(VerifiedMeasurementPublicKey.TryParse(Key(binding!.Key.Id, binding.Key.Value), MeasurementKeyFormat.SPKIDER, out _, out _, out _),  Is.False);
                Assert.That(VerifiedMeasurementPublicKey.TryParse(Key(binding.Key.Id,  spki),              MeasurementKeyFormat.COSEKey, out _, out _, out _),  Is.False);
                Assert.That(VerifiedMeasurementPublicKey.TryParse(Key(binding.Key.Id,  Convert.ToBase64String([ .. Convert.FromBase64String(spki), 0 ])), MeasurementKeyFormat.SPKIDER, out _, out _, out _),  Is.False);

            }

        }

        #endregion

        #region Refuses_changed_proofs_expired_attestations_and_too_little_trust()

        /// <summary>
        /// A changed proof, attestations ended at the time of a later context, and trust in one holder only are refused.
        /// </summary>
        [Test]
        public void Refuses_changed_proofs_expired_attestations_and_too_little_trust()
        {

            var forged = (JObject) POIJSON.Read(raw.ToString(Newtonsoft.Json.Formatting.None).Replace("Chargy POI demo station", "forged station"));
            var later  = TSVectors.ContextOf(anchor, statement, GeneratedAt.AddHours(25));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(forged.ToString(),  Does.Contain("forged station"));
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, TSVectors.ProofOf(forged["poiEvidence"]!["chargingStationProof"]!), EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out _, out _),  Is.False);
                Assert.That(VerifiedMeterKeyBinding.TryVerify(later,   proof,                                                                EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out _, out _),  Is.False);
                Assert.That(RoamingNetworkTrustContext.TryCreate(anchor, statement, anchor.Keys.Take(1), out _, out _, At: GeneratedAt),  Is.False);
            }

        }

        #endregion

        #region COSE_and_metrology_curves_EdDSA_and_MLDSA_normalize_consistently()

        [Test]
        public void COSE_and_metrology_curves_EdDSA_and_MLDSA_normalize_consistently()
        {

            static JObject SPKIJson(Byte[] SPKI)
                => new (new JProperty("@id", Convert.ToHexStringLower(SHA256.HashData(SPKI))),
                        new JProperty("key", Convert.ToBase64String(SPKI)));

            static Byte[] NewECKey(DerObjectIdentifier CurveOID, Boolean Compressed = false)
            {
                var generator = new ECKeyPairGenerator();
                generator.Init(new ECKeyGenerationParameters(CurveOID, new SecureRandom()));
                var pub = (ECPublicKeyParameters) generator.GenerateKeyPair().Public;
                return new SubjectPublicKeyInfo(new AlgorithmIdentifier(X9ObjectIdentifiers.IdECPublicKey, CurveOID),
                                                pub.Q.Normalize().GetEncoded(Compressed)).GetDerEncoded();
            }

            // 1. P-384, Brainpool P-256r1, Ed25519 and ML-DSA-65 round-trip between SPKI-DER and COSEKey with identical CanonicalId
            var edPair    = COSEKeyPair.NewEd25519();
            var edSPKI    = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(edPair.Public).GetDerEncoded();
            var mldsaPair = COSEKeyPair.NewMLDsa65();
            var mldsaSPKI = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(mldsaPair.Public).GetDerEncoded();

            foreach (var (spkiBytes, expectedAlg) in new[] {
                         (NewECKey(SecObjectIdentifiers.      SecP384r1),       "ECDSA-secp384r1"),
                         (NewECKey(TeleTrusTObjectIdentifiers.BrainpoolP256R1), "ECDSA-brainpoolP256r1"),
                         (edSPKI,                                               "EdDSA-Ed25519"),
                         (mldsaSPKI,                                            "ML-DSA-65")
                     })
            {
                Assert.That(VerifiedMeasurementPublicKey.TryParse(SPKIJson(spkiBytes), MeasurementKeyFormat.SPKIDER, out var fromSPKI, out _, out var err), Is.True, err);
                Assert.That(fromSPKI!.Algorithm, Is.EqualTo(expectedAlg));
                Assert.That(fromSPKI.Encodings,  Is.EqualTo(new[] { "COSE_Key", "CBOR", "base64" }));

                var coseJson = new JObject(new JProperty("@id", fromSPKI.CanonicalId),
                                           new JProperty("key", fromSPKI.Value));
                Assert.That(VerifiedMeasurementPublicKey.TryParse(coseJson, MeasurementKeyFormat.COSEKey, out var fromCOSE, out _, out err), Is.True, err);
                Assert.That(fromCOSE!.CanonicalId, Is.EqualTo(fromSPKI.CanonicalId));
                Assert.That(fromCOSE.Value,        Is.EqualTo(fromSPKI.Value));
                Assert.That(fromCOSE.Algorithm,    Is.EqualTo(expectedAlg));
            }

            // 2. secp192r1 (non-COSE metrology curve): compressed and uncompressed SPKI normalize to identical uncompressed SPKI DER
            var p192Gen = new ECKeyPairGenerator();
            p192Gen.Init(new ECKeyGenerationParameters(SecObjectIdentifiers.SecP192r1, new SecureRandom()));
            var p192Pub          = (ECPublicKeyParameters) p192Gen.GenerateKeyPair().Public;
            var p192Uncompressed = new SubjectPublicKeyInfo(new AlgorithmIdentifier(X9ObjectIdentifiers.IdECPublicKey, SecObjectIdentifiers.SecP192r1),
                                                            p192Pub.Q.Normalize().GetEncoded(false)).GetDerEncoded();
            var p192Compressed   = new SubjectPublicKeyInfo(new AlgorithmIdentifier(X9ObjectIdentifiers.IdECPublicKey, SecObjectIdentifiers.SecP192r1),
                                                            p192Pub.Q.Normalize().GetEncoded(true)).GetDerEncoded();

            Assert.That(VerifiedMeasurementPublicKey.TryParse(SPKIJson(p192Uncompressed), MeasurementKeyFormat.SPKIDER, out var uKey, out _, out var uErr), Is.True, uErr);
            Assert.That(VerifiedMeasurementPublicKey.TryParse(SPKIJson(p192Compressed),   MeasurementKeyFormat.SPKIDER, out var cKey, out _, out var cErr), Is.True, cErr);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(uKey!.Algorithm,   Is.EqualTo("ECDSA-secp192r1"));
                Assert.That(uKey.Encodings,    Is.EqualTo(new[] { "SubjectPublicKeyInfo", "DER", "base64" }));
                Assert.That(uKey.CanonicalId,  Is.EqualTo(uKey.Id));
                Assert.That(cKey!.CanonicalId, Is.EqualTo(uKey.CanonicalId));
                Assert.That(cKey.Value,        Is.EqualTo(uKey.Value));
                Assert.That(cKey.Id,           Is.Not.EqualTo(uKey.Id));
            }

            // 3. RSA SPKI is refused as UnsupportedKey
            using var rsa = RSA.Create(2048);
            var rsaSPKI   = rsa.ExportSubjectPublicKeyInfo();
            Assert.That(VerifiedMeasurementPublicKey.TryParse(SPKIJson(rsaSPKI), MeasurementKeyFormat.SPKIDER, out _, out var rsaProblem, out _), Is.False);
            Assert.That(rsaProblem, Is.EqualTo(MeasurementKeyProblem.UnsupportedKey));

        }

        #endregion

        #region Station_meters_station_signers_and_signature_methods_bind_only_when_explicitly_selected()

        [Test]
        public void Station_meters_station_signers_and_signature_methods_bind_only_when_explicitly_selected()
        {

            var changed = (JObject) raw["poiEvidence"]!["chargingStationProof"]!.DeepClone();
            var station = (JObject) changed["roamingNetwork"]!["chargingStationOperators"]![0]!["chargingPools"]![0]!["chargingStations"]!["@leaves"]![0]!["@entity"]!;
            var evse    = (JObject) station["EVSEs"]![0]!;

            var edPair  = COSEKeyPair.NewEd25519();
            var edSPKI  = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(edPair.Public).GetDerEncoded();
            var edKey   = new JObject(new JProperty("@id", Convert.ToHexStringLower(SHA256.HashData(edSPKI))),
                                      new JProperty("key", Convert.ToBase64String(edSPKI)));

            var bpGen   = new ECKeyPairGenerator();
            bpGen.Init(new ECKeyGenerationParameters(TeleTrusTObjectIdentifiers.BrainpoolP256R1, new SecureRandom()));
            var bpSPKI  = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(bpGen.GenerateKeyPair().Public).GetDerEncoded();
            var bpKey   = new JObject(new JProperty("@id", Convert.ToHexStringLower(SHA256.HashData(bpSPKI))),
                                      new JProperty("key", Convert.ToBase64String(bpSPKI)));

            ((JObject) evse["energyMeter"]!)["signatureMethods"] = new JArray("OCMF");
            station["serialNumber"]     = "STATION-WB-2026-09";
            station["signatureMethods"] = new JArray("EDL40", "OCMF");
            station["publicKeys"]       = new JArray(edKey);
            station["energyMeters"]     = new JArray(new JObject(new JProperty("@id",              "DE*POI*SM1"),
                                                                 new JProperty("serialNumber",     "STATION-GRID-METER-01"),
                                                                 new JProperty("signatureMethods", new JArray("EDL40")),
                                                                 new JProperty("publicKeys",       new JArray(bpKey)),
                                                                 new JProperty("created",          "2026-01-01T00:00:00.000Z"),
                                                                 new JProperty("lastChange",       "2026-01-01T00:00:00.000Z")));

            var reattested = Reattest(changed);

            using (Assert.EnterMultipleScope())
            {

                // EVSE meter accepts OCMF, refuses EDL40, and never falls back to station meter or charging station
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var evseBinding, out _, out var err,
                                                              SignatureMethod: "ocmf"), Is.True, err);
                Assert.That(evseBinding!.MeterSource,     Is.EqualTo(MeasurementKeySource.EVSEMeter));
                Assert.That(evseBinding.SignatureMethod,  Is.EqualTo("OCMF"));
                Assert.That(evseBinding.SignatureMethods, Is.EqualTo(new[] { "OCMF" }));

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var methodProblem, out _,
                                                              SignatureMethod: "EDL40"), Is.False);
                Assert.That(methodProblem, Is.EqualTo(MeasurementKeyProblem.UnsupportedSignatureMethod));

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, "STATION-GRID-METER-01", MeasurementKeyFormat.SPKIDER, out _, out var noFallback, out _), Is.False);
                Assert.That(noFallback, Is.EqualTo(MeasurementKeyProblem.IdentityMismatch));

                // Explicit station-meter selection binds Brainpool P-256r1 + EDL40
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, "STATION-GRID-METER-01", MeasurementKeyFormat.SPKIDER, out var stationMeterBinding, out _, out err,
                                                              MeterSource: MeasurementKeySource.StationMeter, SignatureMethod: "edl40"), Is.True, err);
                Assert.That(stationMeterBinding!.MeterId,         Is.EqualTo("DE*POI*SM1"));
                Assert.That(stationMeterBinding.MeterSource,      Is.EqualTo(MeasurementKeySource.StationMeter));
                Assert.That(stationMeterBinding.SignatureMethod,  Is.EqualTo("EDL40"));
                Assert.That(stationMeterBinding.Key.Algorithm,    Is.EqualTo("ECDSA-brainpoolP256r1"));

                // Explicit charging-station selection binds station Ed25519 measurement key
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, "STATION-WB-2026-09", MeasurementKeyFormat.SPKIDER, out var csBinding, out _, out err,
                                                              MeterSource: MeasurementKeySource.ChargingStation, SignatureMethod: "EDL40"), Is.True, err);
                Assert.That(csBinding!.MeterId,         Is.EqualTo("DE*POI*S1"));
                Assert.That(csBinding.MeterSource,      Is.EqualTo(MeasurementKeySource.ChargingStation));
                Assert.That(csBinding.Key.Algorithm,    Is.EqualTo("EdDSA-Ed25519"));

            }

        }

        #endregion

        #region X509_certificate_chains_and_caller_trusted_CA_roots_validate_and_cap_freshness()

        [Test]
        public void X509_certificate_chains_and_caller_trusted_CA_roots_validate_and_cap_freshness()
        {

            using var caKey      = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var caReq            = new CertificateRequest("CN=PTB Metrology Root CA", caKey, HashAlgorithmName.SHA384);
            caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            using var caCert     = caReq.CreateSelfSigned(GeneratedAt.AddDays(-10), GeneratedAt.AddDays(30));

            using var otherCAKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var otherCAReq       = new CertificateRequest("CN=Unrelated Root CA", otherCAKey, HashAlgorithmName.SHA384);
            otherCAReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            using var otherCA    = otherCAReq.CreateSelfSigned(GeneratedAt.AddDays(-10), GeneratedAt.AddDays(30));

            var shortNotAfter    = DateTimeOffset.FromUnixTimeSeconds(GeneratedAt.AddMinutes(5).ToUnixTimeSeconds());
            using var leafKey    = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var leafReq          = new CertificateRequest("CN=CHARGY-POI-METER-001", leafKey, HashAlgorithmName.SHA256);
            leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leafCert   = leafReq.Create(caCert, GeneratedAt.AddHours(-1), shortNotAfter, [ 0x01, 0x02, 0x03, 0x04 ]);

            var leafSPKI         = leafCert.PublicKey.ExportSubjectPublicKeyInfo();
            var caBase64         = Convert.ToBase64String(caCert.RawData);
            var otherCABase64    = Convert.ToBase64String(otherCA.RawData);
            var leafBase64       = Convert.ToBase64String(leafCert.RawData);

            var changed = (JObject) raw["poiEvidence"]!["chargingStationProof"]!.DeepClone();
            var meter   = (JObject) changed["roamingNetwork"]!["chargingStationOperators"]![0]!["chargingPools"]![0]!["chargingStations"]!["@leaves"]![0]!["@entity"]!["EVSEs"]![0]!["energyMeter"]!;
            meter["publicKeys"] = new JArray(new JObject(new JProperty("@id",              Convert.ToHexStringLower(SHA256.HashData(leafSPKI))),
                                                         new JProperty("key",              Convert.ToBase64String(leafSPKI)),
                                                         new JProperty("certificateChain", new JArray(leafBase64, caBase64))));

            var reattested = Reattest(changed);

            var leafOnlyChanged = (JObject) raw["poiEvidence"]!["chargingStationProof"]!.DeepClone();
            var leafOnlyMeter   = (JObject) leafOnlyChanged["roamingNetwork"]!["chargingStationOperators"]![0]!["chargingPools"]![0]!["chargingStations"]!["@leaves"]![0]!["@entity"]!["EVSEs"]![0]!["energyMeter"]!;
            leafOnlyMeter["publicKeys"] = new JArray(new JObject(new JProperty("@id",              Convert.ToHexStringLower(SHA256.HashData(leafSPKI))),
                                                                 new JProperty("key",              Convert.ToBase64String(leafSPKI)),
                                                                 new JProperty("certificateChain", new JArray(leafBase64))));
            var leafOnlyReattested = Reattest(leafOnlyChanged);

            using (Assert.EnterMultipleScope())
            {

                // Without caller CA pins: 2-cert chain is chain-verified, ValidUntil capped by leaf NotAfter (5 min < 23 h attestation)
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var chainVerified, out _, out var err), Is.True, err);
                Assert.That(chainVerified!.CertificateTrust,       Is.EqualTo(VerifiedMeterKeyBinding.ChainVerifiedTrust));
                Assert.That(chainVerified.Evidence.ValidUntil,     Is.EqualTo(shortNotAfter));
                Assert.That(chainVerified.Key.CertificateChain,    Has.Length.EqualTo(2));

                // A 1-certificate leaf-only chain without caller CA pins is refused as UntrustedCertificate, and succeeds when CA-anchored
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, leafOnlyReattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var unanchoredLeafProblem, out _), Is.False);
                Assert.That(unanchoredLeafProblem,                 Is.EqualTo(MeasurementKeyProblem.UntrustedCertificate));

                // With matching caller CA pin: ca-anchored (both 2-cert chain and 1-cert leaf-only chain)
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var caAnchored, out _, out err,
                                                              TrustedCertificates: [ caBase64 ]), Is.True, err);
                Assert.That(caAnchored!.CertificateTrust,          Is.EqualTo(VerifiedMeterKeyBinding.CAAnchoredCertificateTrust));

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, leafOnlyReattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var leafCaAnchored, out _, out err,
                                                              TrustedCertificates: [ caBase64 ]), Is.True, err);
                Assert.That(leafCaAnchored!.CertificateTrust,      Is.EqualTo(VerifiedMeterKeyBinding.CAAnchoredCertificateTrust));

                // With non-matching caller CA pin: UntrustedCertificate
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var untrustedProblem, out _,
                                                              TrustedCertificates: [ otherCABase64 ]), Is.False);
                Assert.That(untrustedProblem, Is.EqualTo(MeasurementKeyProblem.UntrustedCertificate));

                // The P-384 root signing the leaf, when the verifier accepts only P-256 keys signing certificates
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, leafOnlyReattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var notAcceptedProblem, out err,
                                                              TrustedCertificates: [ caBase64 ], AcceptedCertificateAlgorithms: [ "ECDSA-secp256r1" ]), Is.False);
                Assert.That(notAcceptedProblem, Is.EqualTo(MeasurementKeyProblem.UntrustedCertificate));
                Assert.That(err,                Is.EqualTo("The certificate 1 of the measurement public key is signed by a key of the algorithm 'ECDSA-secp384r1', which the verifier does not accept!"));

                // Original proof without certificateChain refused when RequireCertificateChain or TrustedCertificates supplied
                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, proof, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var missingChainProblem, out _,
                                                              RequireCertificateChain: true), Is.False);
                Assert.That(missingChainProblem, Is.EqualTo(MeasurementKeyProblem.UntrustedCertificate));

                // Expired leaf certificate at later evaluation time: InvalidKey
                var afterCertExpiry = TSVectors.ContextOf(anchor, statement, shortNotAfter.AddSeconds(1));
                Assert.That(VerifiedMeterKeyBinding.TryVerify(afterCertExpiry, reattested, EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out _, out var expiredProblem, out _), Is.False);
                Assert.That(expiredProblem, Is.EqualTo(MeasurementKeyProblem.InvalidKey));

            }

        }

        #region An_external_issuer_bounds_the_validity_of_a_chain_on_both_sides()

        /// <summary>
        /// The external issuer a caller trusts bounds the certificate validity of a meter key as the certificates of its chain
        /// do: the later notBefore and the earlier notAfter of all of them, the issuer's included.
        /// </summary>
        [Test]
        public void An_external_issuer_bounds_the_validity_of_a_chain_on_both_sides()
        {

            using var caKey      = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var caReq            = new CertificateRequest("CN=PTB Metrology Root CA", caKey, HashAlgorithmName.SHA384);
            caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            using var caCert     = caReq.CreateSelfSigned(GeneratedAt.AddDays(-10), GeneratedAt.AddDays(30));

            // The same root, of the same key, issued again later and ending earlier: the issuer the caller trusts.
            var reissuedNotBefore  = DateTimeOffset.FromUnixTimeSeconds(GeneratedAt.AddMinutes(-30).ToUnixTimeSeconds());
            var reissuedNotAfter   = DateTimeOffset.FromUnixTimeSeconds(GeneratedAt.AddDays(20).ToUnixTimeSeconds());
            using var reissued     = caReq.CreateSelfSigned(reissuedNotBefore, reissuedNotAfter);

            var leafNotBefore    = DateTimeOffset.FromUnixTimeSeconds(GeneratedAt.AddHours(-1).ToUnixTimeSeconds());
            var leafNotAfter     = DateTimeOffset.FromUnixTimeSeconds(GeneratedAt.AddDays(25).ToUnixTimeSeconds());
            using var leafKey    = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var leafReq          = new CertificateRequest("CN=CHARGY-POI-METER-001", leafKey, HashAlgorithmName.SHA256);
            leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leafCert   = leafReq.Create(caCert, leafNotBefore, leafNotAfter, [ 0x01, 0x02, 0x03, 0x05 ]);

            var leafSPKI         = leafCert.PublicKey.ExportSubjectPublicKeyInfo();

            var changed = (JObject) raw["poiEvidence"]!["chargingStationProof"]!.DeepClone();
            var meter   = (JObject) changed["roamingNetwork"]!["chargingStationOperators"]![0]!["chargingPools"]![0]!["chargingStations"]!["@leaves"]![0]!["@entity"]!["EVSEs"]![0]!["energyMeter"]!;
            meter["publicKeys"] = new JArray(new JObject(new JProperty("@id",              Convert.ToHexStringLower(SHA256.HashData(leafSPKI))),
                                                         new JProperty("key",              Convert.ToBase64String(leafSPKI)),
                                                         new JProperty("certificateChain", new JArray(Convert.ToBase64String(leafCert.RawData)))));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedMeterKeyBinding.TryVerify(context, Reattest(changed), EVSEId, Serial, MeasurementKeyFormat.SPKIDER, out var binding, out _, out var error,
                                                              TrustedCertificates: [ Convert.ToBase64String(reissued.RawData) ]),  Is.True, error);

                Assert.That(binding!.CertificateTrust,          Is.EqualTo(VerifiedMeterKeyBinding.CAAnchoredCertificateTrust));
                Assert.That(binding.Key.CertificateNotBefore,   Is.EqualTo(reissuedNotBefore), "the issuer's, later than the leaf's");
                Assert.That(binding.Key.CertificateNotAfter,    Is.EqualTo(reissuedNotAfter),  "the issuer's, earlier than the leaf's");

            }

        }

        #endregion

        private static RoamingNetworkProof Reattest(JObject ChangedProof)
        {

            Assert.That(TSVectors.ProofOf(ChangedProof).TryCalculateETag(out var root, out var error), Is.True, error);

            var commitId = Convert.ToHexStringLower(SHA256.HashData(root.Digest.AsSpan()));
            ChangedProof["commitId"] = commitId;
            ChangedProof["revision"] = 2;

            var index = 0;
            foreach (var attestation in ChangedProof["attestations"]!.Cast<JObject>())
            {
                attestation["eTag"]     = root.ToJSON();
                attestation["commitId"] = commitId;
                attestation["revision"] = 2;
                Assert.That(RoamingNetworkAttestation.TryParse(attestation, out var parsed, out error), Is.True, error);
                attestation["value"]    = TSVectors.Sign(index++ == 0 ? (Byte) 42 : (Byte) 44, parsed!.GetSigningBytes());
            }

            return TSVectors.ProofOf(ChangedProof);

        }

        #endregion

    }

}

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
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// The composite ML-DSA measurement public keys of RFC 10073 (P8), as WWCP_POI.TS takes and refuses them: one exact
    /// DER identity in the network and in the binding of a meter key, no COSE form, malformed DER and components refused.
    /// </summary>
    [TestFixture]
    public class CompositeMeasurementKeyTests
    {

        #region Data

        private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-11-01T00:16:21.000Z");

        public static readonly Object[] Profiles = [
            new Object[] { "1.3.6.1.5.5.7.6.39", "MLDSA44-Ed25519-SHA512",    "ML-DSA-44", "Ed25519" },
            new Object[] { "1.3.6.1.5.5.7.6.46", "MLDSA65-ECDSA-P384-SHA512", "ML-DSA-65", "P384"    },
            new Object[] { "1.3.6.1.5.5.7.6.48", "MLDSA65-Ed25519-SHA512",    "ML-DSA-65", "Ed25519" },
            new Object[] { "1.3.6.1.5.5.7.6.49", "MLDSA87-ECDSA-P384-SHA512", "ML-DSA-87", "P384"    },
            new Object[] { "1.3.6.1.5.5.7.6.51", "MLDSA87-Ed448-SHAKE256",    "ML-DSA-87", "Ed448"   }
        ];

        #endregion

        #region Helpers

        private static Byte[] MLDSAKey(String Set)
        {
            var generator = new MLDsaKeyPairGenerator();
            generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(),
                                                            Set switch {
                                                                "ML-DSA-44" => MLDsaParameters.ml_dsa_44,
                                                                "ML-DSA-65" => MLDsaParameters.ml_dsa_65,
                                                                _           => MLDsaParameters.ml_dsa_87
                                                            }));
            return ((MLDsaPublicKeyParameters) generator.GenerateKeyPair().Public).GetEncoded();
        }

        private static Byte[] TraditionalKey(String Curve)
        {

            if (Curve == "P384")
            {
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
                var point = ecdsa.ExportParameters(false).Q;
                return [ 0x04, .. point.X!, .. point.Y! ];
            }

            return Curve == "Ed25519"
                       ? new Ed25519PrivateKeyParameters(new SecureRandom()).GeneratePublicKey().GetEncoded()
                       : new Ed448PrivateKeyParameters  (new SecureRandom()).GeneratePublicKey().GetEncoded();

        }

        private static Byte[] SPKI(String OID, Byte[] Raw, Asn1Encodable? Parameters = null, Int32 PadBits = 0)

            => new SubjectPublicKeyInfo(Parameters is null
                                            ? new AlgorithmIdentifier(new DerObjectIdentifier(OID))
                                            : new AlgorithmIdentifier(new DerObjectIdentifier(OID), Parameters),
                                        new DerBitString(Raw, PadBits)).GetDerEncoded();

        private static JObject KeyJSON(Byte[] DER, params Byte[][] Chain)
        {

            var json = new JObject(new JProperty("@id", Convert.ToHexStringLower(SHA256.HashData(DER))),
                                   new JProperty("key", Convert.ToBase64String(DER)));

            if (Chain.Length > 0)
                json.Add("certificateChain", new JArray(Chain.Select(Convert.ToBase64String)));

            return json;

        }

        private static String? ModelError(Byte[] DER)
        {
            try
            {
                _ = new MeasurementPublicKey(DER);
                return null;
            }
            catch (ArgumentException e)
            {
                return e.Message;
            }
        }

        #endregion


        #region A_composite_key_has_one_exact_DER_identity_in_the_network_and_the_meter_binding

        [TestCaseSource(nameof(Profiles))]
        public void A_composite_key_has_one_exact_DER_identity_in_the_network_and_the_meter_binding(String OID, String Algorithm, String MLDSA, String Curve)
        {

            var der  = SPKI(OID, [ .. MLDSAKey(MLDSA), .. TraditionalKey(Curve) ]);
            var json = KeyJSON(der);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(ModelError(der),                                      Is.Null);
                Assert.That(new MeasurementPublicKey(der).Algorithm,              Is.EqualTo(Algorithm));

                Assert.That(VerifiedMeasurementPublicKey.TryParse(json, MeasurementKeyFormat.SPKIDER, out var key, out _, out var error), Is.True, error);
                Assert.That(key!.Algorithm,                                       Is.EqualTo(Algorithm));
                Assert.That(key.Value,                                            Is.EqualTo(json["key"]!.Value<String>()));
                Assert.That(key.CanonicalId,                                      Is.EqualTo(json["@id"]!.Value<String>()));
                Assert.That(key.Encodings,                                        Is.EqualTo(new[] { "SubjectPublicKeyInfo", "DER", "base64" }));

                // No COSE form.
                Assert.That(VerifiedMeasurementPublicKey.TryParse(json, MeasurementKeyFormat.COSEKey, out _, out _, out _), Is.False);

                // A declared algorithm must be the one of the key (P12).
                var declared = (JObject) json.DeepClone();
                declared["algorithm"] = Algorithm;
                Assert.That(VerifiedMeasurementPublicKey.TryParse(declared, MeasurementKeyFormat.SPKIDER, out _, out _, out var declaredError), Is.True, declaredError);

                declared["algorithm"] = MLDSA;
                Assert.That(VerifiedMeasurementPublicKey.TryParse(declared, MeasurementKeyFormat.SPKIDER, out _, out _, out var mismatch), Is.False);
                Assert.That(mismatch,  Is.EqualTo("The declared measurement key algorithm does not match the key!"));

            }

        }

        #endregion

        #region Malformed_DER_and_components_are_refused_even_with_a_recomputed_identification

        [TestCaseSource(nameof(Profiles))]
        public void Malformed_DER_and_components_are_refused_even_with_a_recomputed_identification(String OID, String Algorithm, String MLDSA, String Curve)
        {

            var first   = MLDSAKey(MLDSA);
            var second  = TraditionalKey(Curve);
            Byte[] raw  = [ .. first, .. second ];
            var der     = SPKI(OID, raw);
            var other   = OID == "1.3.6.1.5.5.7.6.39" ? "1.3.6.1.5.5.7.6.48" : "1.3.6.1.5.5.7.6.39";

            var refused = new List<(String What, Byte[] DER, String? Words)> {
                ("unused bits",                 SPKI(OID, raw, PadBits: 1),                                 null),
                ("NULL parameters",             SPKI(OID, raw, DerNull.Instance),                           "Composite SPKI requires DER, absent parameters and zero unused bits"),
                ("a byte after it",             [ .. der, 0x00 ],                                           null),
                ("another profile",             SPKI(other, raw),                                           "Invalid composite public key length"),
                ("only the ML-DSA key",         SPKI(OID, first),                                           "Invalid composite public key length"),
                ("a byte less",                 SPKI(OID, raw[1..]),                                        "Invalid composite public key length"),
                ("an empty ML-DSA key",         SPKI(OID, [ .. new Byte[first.Length], .. second ]),        "Empty ML-DSA component"),
                ("a traditional key of zeros",  SPKI(OID, [ .. first, .. new Byte[second.Length] ]),        $"Invalid {Curve} component"),
                ("a traditional key of 0xFF",   SPKI(OID, [ .. first, .. Enumerable.Repeat((Byte) 0xFF, second.Length) ]), $"Invalid {Curve} component")
            };

            // Swapped components are refused only where the tail of the ML-DSA key can not be a traditional key: an
            // uncompressed P-384 point starts with 0x04 and lies on the curve. The tail of a random ML-DSA key is a valid
            // Ed25519 or Ed448 point about every second time, and any bytes are an ML-DSA key: a swap is not seen there.
            if (Curve == "P384")
                refused.Add(("the components swapped", SPKI(OID, [ .. second, .. first ]), null));

            using (Assert.EnterMultipleScope())
            {

                foreach (var (what, bad, words) in refused)
                {

                    Assert.That(ModelError(bad),  Is.Not.Null, what);
                    Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(bad), MeasurementKeyFormat.SPKIDER, out var key, out var problem, out var error), Is.False, what);
                    Assert.That(key,      Is.Null,                                   what);
                    Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.InvalidKey), what);

                    if (words is not null)
                    {
                        Assert.That(error,            Is.EqualTo($"Invalid measurement key: {words}"),                          what);
                        Assert.That(ModelError(bad),  Is.EqualTo($"A measurement public key must be a SubjectPublicKeyInfo: {words}"), what);
                    }

                }

                // Unused bits: the binding refuses them before it reads the algorithm, the network in the words of the composite key.
                Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(SPKI(OID, raw, PadBits: 1)), MeasurementKeyFormat.SPKIDER, out _, out _, out var padError), Is.False);
                Assert.That(padError,                               Is.EqualTo("A measurement SubjectPublicKeyInfo bit string must have zero unused pad bits!"));
                Assert.That(ModelError(SPKI(OID, raw, PadBits: 1)), Is.EqualTo("A measurement public key must be a SubjectPublicKeyInfo: Composite SPKI requires DER, absent parameters and zero unused bits"));

                // The neutral element of an Edwards curve.
                if (Curve != "P384")
                {
                    var neutral = new Byte[second.Length];
                    neutral[0]  = 0x01;
                    Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(SPKI(OID, [ .. first, .. neutral ])), MeasurementKeyFormat.SPKIDER, out _, out _, out var neutralError), Is.False);
                    Assert.That(neutralError,  Is.EqualTo($"Invalid measurement key: Invalid {Curve} component"));
                }

                // Neither component may change under the original identification.
                foreach (var offset in new[] { 0, first.Length })
                {
                    var changed = raw.ToArray();
                    changed[offset] ^= 1;
                    var json = KeyJSON(der);
                    json["key"] = Convert.ToBase64String(SPKI(OID, changed));
                    Assert.That(VerifiedMeasurementPublicKey.TryParse(json, MeasurementKeyFormat.SPKIDER, out _, out _, out _), Is.False, $"offset {offset}");
                }

            }

        }

        #endregion

        #region A_composite_leaf_is_bound_byte_for_byte_while_its_CA_signs_with_ECDSA

        [Test]
        public void A_composite_leaf_is_bound_byte_for_byte_while_its_CA_signs_with_ECDSA()
        {

            var der = SPKI("1.3.6.1.5.5.7.6.39", [ .. MLDSAKey("ML-DSA-44"), .. TraditionalKey("Ed25519") ]);

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var rootRequest    = new CertificateRequest("CN=Test Metrology Root CA", rootKey, HashAlgorithmName.SHA256);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            using var root     = rootRequest.CreateSelfSigned(At.AddDays(-10), At.AddDays(30));

            var leafRequest    = new CertificateRequest(new X500DistinguishedName("CN=CHARGY-POI-METER-001"),
                                                        PublicKey.CreateFromSubjectPublicKeyInfo(der, out _),
                                                        HashAlgorithmName.SHA256);
            leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leaf     = leafRequest.Create(root.SubjectName, X509SignatureGenerator.CreateForECDsa(rootKey), At.AddDays(-10), At.AddDays(30), [ 2 ]);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(der, leaf.RawData, root.RawData), MeasurementKeyFormat.SPKIDER, out var key, out _, out var error, At), Is.True, error);
                Assert.That(key!.Algorithm,               Is.EqualTo("MLDSA44-Ed25519-SHA512"));
                Assert.That(key.CertificateChain.Length,  Is.EqualTo(2));

                var otherKey = SPKI("1.3.6.1.5.5.7.6.39", [ .. MLDSAKey("ML-DSA-44"), .. TraditionalKey("Ed25519") ]);
                Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(otherKey, leaf.RawData, root.RawData), MeasurementKeyFormat.SPKIDER, out _, out _, out var otherError, At), Is.False);
                Assert.That(otherError,  Is.EqualTo("The first certificate of a measurement public key must be the one of the key!"));

                // A composite key does not sign certificates of the chain: no verifier accepts its algorithm by default.
                Assert.That(VerifiedMeasurementPublicKey.DefaultAcceptedCertificateAlgorithms, Has.None.StartsWith("MLDSA"));

            }

        }

        #endregion

    }

}

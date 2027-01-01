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

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

using X509Extension = System.Security.Cryptography.X509Certificates.X509Extension;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// The rules of SPECIFICATION.md 14.1 for the X.509 certificateChain of a measurement public key: its length, X.509 v3,
    /// one signature algorithm inside and outside the TBSCertificate, no repeated extensions, only understood extensions
    /// critical, pathLenConstraint, no CA as end-entity certificate, a critical extendedKeyUsage allowing any usage, and
    /// signatures of SHA-2 by keys of accepted algorithms, RSA of at least 2048 bits; for a caller-trusted CA issuing the
    /// chain as well.
    /// </summary>
    [TestFixture]
    public class MeterCertificateChainRuleTests
    {

        #region Data

        private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-11-01T00:16:21.000Z");

        private const String LeafName  = "CN=CHARGY-POI-METER-001";
        private const String RootName  = "CN=Test Metrology Root CA";

        private static readonly HashAlgorithmName SHA256 = HashAlgorithmName.SHA256;

        #endregion

        #region Helpers

        private static CertificateRequest Request(String Name, AsymmetricAlgorithm Key, HashAlgorithmName Hash, Boolean? CA, Int32? PathLength = null)
        {

            var request = new CertificateRequest(new X500DistinguishedName(Name), new PublicKey(Key), Hash);

            if (CA == true)
            {
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, PathLength.HasValue, PathLength ?? 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            }

            else if (CA == false)
            {
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            }

            return request;

        }

        private static X509SignatureGenerator SignerOf(AsymmetricAlgorithm Key, Boolean PSS = false)

            => Key switch {
                   ECDsa ecdsa => X509SignatureGenerator.CreateForECDsa(ecdsa),
                   RSA   rsa   => X509SignatureGenerator.CreateForRSA(rsa, PSS ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1),
                   _           => throw new ArgumentException("Unsupported key!")
               };

        private static Byte[] Issue(CertificateRequest Request, String IssuerName, X509SignatureGenerator Signer, Byte Serial)
        {
            using var certificate = Request.Create(new X500DistinguishedName(IssuerName), Signer, At.AddDays(-10), At.AddDays(30), [ Serial ]);
            return certificate.RawData;
        }

        private static Byte[] Root(AsymmetricAlgorithm Key, Int32? PathLength = null, String Name = RootName, Boolean PSS = false, HashAlgorithmName? Hash = null)
            => Issue(Request(Name, Key, Hash ?? SHA256, true, PathLength), Name, SignerOf(Key, PSS), 1);

        private static Byte[] Leaf(ECDsa LeafKey, AsymmetricAlgorithm IssuerKey, String IssuerName = RootName, Boolean PSS = false, HashAlgorithmName? Hash = null, Action<CertificateRequest>? Change = null, X509SignatureGenerator? Signer = null)
        {
            var request = Request(LeafName, LeafKey, Hash ?? SHA256, false);
            Change?.Invoke(request);
            return Issue(request, IssuerName, Signer ?? SignerOf(IssuerKey, PSS), 2);
        }

        /// <summary>
        /// Signs with SHA-1, which .NET does not sign certificates with: ecdsa-with-SHA1, or RSASSA-PSS of its default hash.
        /// </summary>
        private sealed class SHA1Signer(AsymmetricAlgorithm Key) : X509SignatureGenerator
        {

            protected override PublicKey BuildPublicKey()
                => new (Key);

            public override Byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName HashAlgorithm)
                => (Key is RSA
                        ? new AlgorithmIdentifier(new DerObjectIdentifier("1.2.840.113549.1.1.10"), new DerSequence())
                        : new AlgorithmIdentifier(new DerObjectIdentifier("1.2.840.10045.4.1"))).GetDerEncoded();

            public override Byte[] SignData(Byte[] Data, HashAlgorithmName HashAlgorithm)
                => Key is RSA rsa
                       ? rsa.SignData(Data, HashAlgorithmName.SHA1, RSASignaturePadding.Pss)
                       : ((ECDsa) Key).SignData(Data, HashAlgorithmName.SHA1, DSASignatureFormat.Rfc3279DerSequence);

        }

        /// <summary>
        /// Sign the changed TBSCertificate of the given certificate again, with the given outer signature algorithm or its own.
        /// </summary>
        private static Byte[] Resign(Byte[]                                                Certificate,
                                     ECDsa                                                 IssuerKey,
                                     Func<List<Asn1Encodable>, List<Asn1Encodable>>        ChangeTBS,
                                     AlgorithmIdentifier?                                  OuterAlgorithm   = null)
        {

            var certificate  = Asn1Sequence.GetInstance(Certificate);
            var tbs          = new DerSequence(ChangeTBS([.. Asn1Sequence.GetInstance(certificate[0])]).ToArray());
            var signature    = IssuerKey.SignData(tbs.GetDerEncoded(), SHA256, DSASignatureFormat.Rfc3279DerSequence);

            return new DerSequence(tbs, OuterAlgorithm ?? certificate[1], new DerBitString(signature)).GetDerEncoded();

        }

        private static JObject KeyJSON(ECDsa LeafKey, params Byte[][] Chain)
        {
            var spki = LeafKey.ExportSubjectPublicKeyInfo();
            return new JObject(new JProperty("@id",              Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(spki))),
                               new JProperty("key",              Convert.ToBase64String(spki)),
                               new JProperty("certificateChain", new JArray(Chain.Select(Convert.ToBase64String))));
        }

        private static void Accepted(JObject Key, IEnumerable<Byte[]>? Trusted = null, IEnumerable<String>? AcceptedAlgorithms = null)
        {

            var ok = VerifiedMeasurementPublicKey.TryParse(Key,
                                                           MeasurementKeyFormat.SPKIDER,
                                                           out _,
                                                           out _,
                                                           out var error,
                                                           At,
                                                           Trusted?.Select(Convert.ToBase64String),
                                                           AcceptedCertificateAlgorithms: AcceptedAlgorithms);

            Assert.That(ok, Is.True, error);

        }

        private static void Refused(JObject Key, MeasurementKeyProblem Problem, String Error, IEnumerable<Byte[]>? Trusted = null, IEnumerable<String>? AcceptedAlgorithms = null)
        {

            var ok = VerifiedMeasurementPublicKey.TryParse(Key,
                                                           MeasurementKeyFormat.SPKIDER,
                                                           out _,
                                                           out var problem,
                                                           out var error,
                                                           At,
                                                           Trusted?.Select(Convert.ToBase64String),
                                                           AcceptedCertificateAlgorithms: AcceptedAlgorithms);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(ok,       Is.False);
                Assert.That(problem,  Is.EqualTo(Problem));
                Assert.That(error,    Is.EqualTo(Error));
            }

        }

        /// <summary>
        /// A critical certificatePolicies extension of anyPolicy, an extension a verifier does not evaluate.
        /// </summary>
        private static X509Extension CertificatePolicies(Boolean Critical)
            => new ("2.5.29.32", [ 0x30, 0x08, 0x30, 0x06, 0x06, 0x04, 0x55, 0x1D, 0x20, 0x00 ], Critical);

        #endregion


        #region A_chain_holds_at_most_four_certificates()

        [Test]
        public void A_chain_holds_at_most_four_certificates()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var ca1Key   = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var ca2Key   = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var ca3Key   = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var root  = Root(rootKey);
            var ca1   = Issue(Request("CN=CA 1", ca1Key, SHA256, true), RootName, SignerOf(rootKey), 11);
            var ca2   = Issue(Request("CN=CA 2", ca2Key, SHA256, true), "CN=CA 1", SignerOf(ca1Key),  12);
            var ca3   = Issue(Request("CN=CA 3", ca3Key, SHA256, true), "CN=CA 2", SignerOf(ca2Key),  13);

            Accepted(KeyJSON(leafKey, Leaf(leafKey, ca2Key, "CN=CA 2"), ca2, ca1, root));

            Refused (KeyJSON(leafKey, Leaf(leafKey, ca3Key, "CN=CA 3"), ca3, ca2, ca1, root),
                     MeasurementKeyProblem.InvalidKey,
                     "The certificateChain of a measurement public key must not hold more than 4 certificates!");

        }

        #endregion

        #region A_certificate_is_given_once()

        [Test]
        public void A_certificate_is_given_once()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var root = Root(rootKey);

            Refused(KeyJSON(leafKey, Leaf(leafKey, rootKey), root, root),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 3 of the measurement public key appears more than once in its certificateChain!");

        }

        #endregion

        #region Every_certificate_is_X509_v3_of_one_signature_algorithm_and_no_repeated_extension()

        [Test]
        public void Every_certificate_is_X509_v3_of_one_signature_algorithm_and_no_repeated_extension()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var root = Root(rootKey);
            var leaf = Leaf(leafKey, rootKey);

            // Signed again unchanged: still accepted
            Accepted(KeyJSON(leafKey, Resign(leaf, rootKey, tbs => tbs), root));

            // X.509 v1: neither version nor extensions
            Refused(KeyJSON(leafKey, Resign(leaf, rootKey, tbs => [.. tbs.Where(element => element is not Asn1TaggedObject)]), root),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 1 of the measurement public key must be an X.509 v3 certificate!");

            // ecdsa-with-SHA384 outside, ecdsa-with-SHA256 inside
            Refused(KeyJSON(leafKey, Resign(leaf, rootKey, tbs => tbs, new AlgorithmIdentifier(new DerObjectIdentifier("1.2.840.10045.4.3.3"))), root),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 1 of the measurement public key names another signature algorithm inside its TBSCertificate than outside!");

            // basicConstraints twice
            Refused(KeyJSON(leafKey, Resign(leaf, rootKey, tbs => [.. tbs.Select(element => element is Asn1TaggedObject tagged && tagged.HasContextTag(3)
                                                                                                 ? new DerTaggedObject(true, 3, Twice(Asn1Sequence.GetInstance(tagged.GetExplicitBaseObject())))
                                                                                                 : element)]), root),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 1 of the measurement public key repeats the extension '2.5.29.19'!");

            static DerSequence Twice(Asn1Sequence Extensions)
                => new (Extensions.Cast<Asn1Encodable>().Append(Extensions[0]).ToArray());

        }

        #endregion

        #region Only_understood_extensions_are_critical()

        [Test]
        public void Only_understood_extensions_are_critical()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var caKey    = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var root = Root(rootKey);

            Accepted(KeyJSON(leafKey, Leaf(leafKey, rootKey, Change: request => request.CertificateExtensions.Add(CertificatePolicies(false))), root));

            Refused (KeyJSON(leafKey, Leaf(leafKey, rootKey, Change: request => request.CertificateExtensions.Add(CertificatePolicies(true))), root),
                     MeasurementKeyProblem.InvalidKey,
                     "The certificate 1 of the measurement public key marks the extension '2.5.29.32' critical, which a verifier does not evaluate!");

            var caRequest = Request("CN=CA 1", caKey, SHA256, true);
            caRequest.CertificateExtensions.Add(CertificatePolicies(true));
            var ca = Issue(caRequest, RootName, SignerOf(rootKey), 11);

            Refused (KeyJSON(leafKey, Leaf(leafKey, caKey, "CN=CA 1"), ca, root),
                     MeasurementKeyProblem.InvalidKey,
                     "The certificate 2 of the measurement public key marks the extension '2.5.29.32' critical, which a verifier does not evaluate!");

        }

        #endregion

        #region The_pathLenConstraint_limits_the_intermediate_CAs_below()

        [Test]
        public void The_pathLenConstraint_limits_the_intermediate_CAs_below()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var caKey    = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ca    = Issue(Request("CN=CA 1", caKey, SHA256, true), RootName, SignerOf(rootKey), 11);
            var leaf  = Leaf(leafKey, caKey, "CN=CA 1");

            Accepted(KeyJSON(leafKey, leaf, ca, Root(rootKey, PathLength: 1)));
            Accepted(KeyJSON(leafKey, leaf, ca, Root(rootKey)));

            Refused (KeyJSON(leafKey, leaf, ca, Root(rootKey, PathLength: 0)),
                     MeasurementKeyProblem.InvalidKey,
                     "The certificate 3 of the measurement public key allows 0 intermediate CA certificates below it, but 1 follow!");

            // A self-issued CA certificate (a new key of the root) is not counted
            using var newRootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var selfIssued = Issue(Request(RootName, newRootKey, SHA256, true), RootName, SignerOf(rootKey), 12);

            Accepted(KeyJSON(leafKey, Leaf(leafKey, newRootKey), selfIssued, Root(rootKey, PathLength: 0)));

        }

        #endregion

        #region The_pathLenConstraint_of_a_caller_trusted_CA_holds_as_well()

        [Test]
        public void The_pathLenConstraint_of_a_caller_trusted_CA_holds_as_well()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var caKey    = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ca   = Issue(Request("CN=CA 1", caKey, SHA256, true), RootName, SignerOf(rootKey), 11);
            var key  = KeyJSON(leafKey, Leaf(leafKey, caKey, "CN=CA 1"), ca);

            Accepted(key, Trusted: [ Root(rootKey, PathLength: 1) ]);

            Refused (key,
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The caller-trusted CA certificate issuing the measurement certificate chain allows 0 intermediate CA certificates below it, but 1 follow!",
                     Trusted: [ Root(rootKey, PathLength: 0) ]);

        }

        #endregion

        #region The_end_entity_certificate_is_no_CA()

        [Test]
        public void The_end_entity_certificate_is_no_CA()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest(new X500DistinguishedName(LeafName), new PublicKey(leafKey), SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));

            Refused(KeyJSON(leafKey, Issue(request, RootName, SignerOf(rootKey), 2), Root(rootKey)),
                    MeasurementKeyProblem.InvalidKey,
                    "The end-entity measurement certificate must not be a CA certificate!");

        }

        #endregion

        #region A_critical_extendedKeyUsage_of_the_end_entity_certificate_allows_any_usage()

        [Test]
        public void A_critical_extendedKeyUsage_of_the_end_entity_certificate_allows_any_usage()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var root         = Root(rootKey);
            var clientAuth   = new Oid("1.3.6.1.5.5.7.3.2");
            var anyUsage     = new Oid("2.5.29.37.0");

            Accepted(KeyJSON(leafKey, Leaf(leafKey, rootKey, Change: request => request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { clientAuth }, false))), root));
            Accepted(KeyJSON(leafKey, Leaf(leafKey, rootKey, Change: request => request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { clientAuth, anyUsage }, true))), root));

            Refused (KeyJSON(leafKey, Leaf(leafKey, rootKey, Change: request => request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { clientAuth }, true))), root),
                     MeasurementKeyProblem.InvalidKey,
                     "The critical extendedKeyUsage of the end-entity measurement certificate must allow anyExtendedKeyUsage!");

        }

        #endregion

        #region Certificates_are_signed_with_SHA2()

        [Test]
        public void Certificates_are_signed_with_SHA2()
        {

            using var rootKey     = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var rsaRootKey  = RSA.Create(2048);
            using var leafKey     = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            Refused(KeyJSON(leafKey, Leaf(leafKey, rootKey, Signer: new SHA1Signer(rootKey)), Root(rootKey)),
                    MeasurementKeyProblem.UntrustedCertificate,
                    "The certificate 1 of the measurement public key is signed with the signature algorithm '1.2.840.10045.4.1', which is not permitted!");

            Accepted(KeyJSON(leafKey, Leaf(leafKey, rsaRootKey, PSS: true, Hash: HashAlgorithmName.SHA384), Root(rsaRootKey)));

            Refused (KeyJSON(leafKey, Leaf(leafKey, rsaRootKey, Signer: new SHA1Signer(rsaRootKey)), Root(rsaRootKey)),
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The certificate 1 of the measurement public key is signed with RSASSA-PSS of a hash other than SHA-256, SHA-384 or SHA-512!");

        }

        #endregion

        #region RSA_keys_signing_certificates_have_2048_bits()

        [Test]
        public void RSA_keys_signing_certificates_have_2048_bits()
        {

            using var rsa2048  = RSA.Create(2048);
            using var rsa1024  = RSA.Create(1024);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            Accepted(KeyJSON(leafKey, Leaf(leafKey, rsa2048), Root(rsa2048)));

            Refused (KeyJSON(leafKey, Leaf(leafKey, rsa1024), Root(rsa1024)),
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The certificate 1 of the measurement public key is signed by an RSA key of 1024 bits, fewer than 2048!");

            Refused (KeyJSON(leafKey, Leaf(leafKey, rsa2048), Root(rsa2048)),
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The certificate 1 of the measurement public key is signed by a key of the algorithm 'RSA', which the verifier does not accept!",
                     AcceptedAlgorithms: [ "ECDSA-secp256r1" ]);

        }

        #endregion

        #region Only_keys_of_accepted_algorithms_sign_certificates()

        [Test]
        public void Only_keys_of_accepted_algorithms_sign_certificates()
        {

            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var key = KeyJSON(leafKey, Leaf(leafKey, rootKey), Root(rootKey));

            Accepted(key);
            Accepted(key, AcceptedAlgorithms: [ "ECDSA-secp384r1" ]);

            Refused (key,
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The certificate 1 of the measurement public key is signed by a key of the algorithm 'ECDSA-secp384r1', which the verifier does not accept!",
                     AcceptedAlgorithms: [ "ECDSA-secp256r1" ]);

        }

        #endregion

        #region An_ML_DSA_CA_signs_certificates()

        [Test]
        public void An_ML_DSA_CA_signs_certificates()
        {

            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var generator = new MLDsaKeyPairGenerator();
            generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_65));
            var rootKeys  = generator.GenerateKeyPair();
            var signer    = new Asn1SignatureFactory("ML-DSA-65", rootKeys.Private);

            Byte[] Certificate(String Subject, Org.BouncyCastle.Crypto.AsymmetricKeyParameter PublicKey, Boolean CA, Int32 Serial)
            {

                var certificate = new X509V3CertificateGenerator();
                certificate.SetSerialNumber(BigInteger.ValueOf(Serial));
                certificate.SetIssuerDN (new X509Name(RootName));
                certificate.SetSubjectDN(new X509Name(Subject));
                certificate.SetNotBefore(At.AddDays(-10).UtcDateTime);
                certificate.SetNotAfter (At.AddDays(30). UtcDateTime);
                certificate.SetPublicKey(PublicKey);
                certificate.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(CA));
                certificate.AddExtension(X509Extensions.KeyUsage,         true, new KeyUsage(CA ? KeyUsage.KeyCertSign : KeyUsage.DigitalSignature));

                return certificate.Generate(signer).GetEncoded();

            }

            var root = Certificate(RootName, rootKeys.Public, true, 1);
            var leaf = Certificate(LeafName, PublicKeyFactory.CreateKey(leafKey.ExportSubjectPublicKeyInfo()), false, 2);

            Accepted(KeyJSON(leafKey, leaf, root));
            Accepted(KeyJSON(leafKey, leaf), Trusted: [ root ]);

            Refused (KeyJSON(leafKey, leaf, root),
                     MeasurementKeyProblem.UntrustedCertificate,
                     "The certificate 1 of the measurement public key is signed by a key of the algorithm 'ML-DSA-65', which the verifier does not accept!",
                     AcceptedAlgorithms: [ "ML-DSA-87" ]);

        }

        #endregion

        #region A_caller_trusted_CA_issuing_the_chain_obeys_the_same_rules()

        [Test]
        public void A_caller_trusted_CA_issuing_the_chain_obeys_the_same_rules()
        {

            using var rsa1024  = RSA.Create(1024);
            using var rootKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var leafKey  = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            Refused(KeyJSON(leafKey, Leaf(leafKey, rsa1024)),
                    MeasurementKeyProblem.UntrustedCertificate,
                    "The certificate 1 of the measurement public key is signed by an RSA key of 1024 bits, fewer than 2048!",
                    Trusted: [ Root(rsa1024) ]);

            var rootRequest = Request(RootName, rootKey, SHA256, true);
            rootRequest.CertificateExtensions.Add(CertificatePolicies(true));
            var root = Issue(rootRequest, RootName, SignerOf(rootKey), 1);

            Refused(KeyJSON(leafKey, Leaf(leafKey, rootKey)),
                    MeasurementKeyProblem.UntrustedCertificate,
                    "The caller-trusted CA certificate issuing the measurement certificate chain marks the extension '2.5.29.32' critical, which a verifier does not evaluate!",
                    Trusted: [ root ]);

            Refused(KeyJSON(leafKey, Leaf(leafKey, rootKey)),
                    MeasurementKeyProblem.UntrustedCertificate,
                    "A caller-trusted CA certificate repeats the extension '2.5.29.19'!",
                    Trusted: [ Resign(Root(rootKey), rootKey, tbs => [.. tbs.Select(element => element is Asn1TaggedObject tagged && tagged.HasContextTag(3)
                                                                                                     ? new DerTaggedObject(true, 3, new DerSequence(Asn1Sequence.GetInstance(tagged.GetExplicitBaseObject()).Cast<Asn1Encodable>().
                                                                                                                                                        Append(Asn1Sequence.GetInstance(tagged.GetExplicitBaseObject())[0]).ToArray()))
                                                                                                     : element)]) ]);

            Accepted(KeyJSON(leafKey, Leaf(leafKey, rootKey)), Trusted: [ Root(rootKey) ]);

            // 1a. Unanchored 1-certificate chain is refused
            Refused(KeyJSON(leafKey, Leaf(leafKey, rootKey)),
                    MeasurementKeyProblem.UntrustedCertificate,
                    "A certificateChain of one certificate has no issuing CA certificate in the chain or in trustedCertificates!");

            // 1b. Malformed critical extendedKeyUsage ASN.1 returns InvalidKey without throwing
            var malformedEkuLeaf = Leaf(leafKey, rootKey, Change: req => req.CertificateExtensions.Add(new X509Extension("2.5.29.37", [ 0x30, 0x05, 0x06, 0x09, 0x55 ], true)));
            Refused(KeyJSON(leafKey, malformedEkuLeaf, Root(rootKey)),
                    MeasurementKeyProblem.InvalidKey,
                    "The critical extendedKeyUsage of the end-entity measurement certificate must allow anyExtendedKeyUsage!");

            // 1c. Negative pathLenConstraint (-1) on CA or end-entity certificate is refused as invalid basicConstraints
            var negPathRequest = new CertificateRequest(new X500DistinguishedName(LeafName), new PublicKey(leafKey), SHA256);
            negPathRequest.CertificateExtensions.Add(new X509Extension("2.5.29.19", new DerSequence(DerBoolean.True, DerInteger.ValueOf(-1)).GetDerEncoded(), true));
            negPathRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            Refused(KeyJSON(leafKey, Issue(negPathRequest, RootName, SignerOf(rootKey), 2), Root(rootKey)),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 1 of the measurement public key has an invalid basicConstraints extension!");

            // 1d. DER writes no default: a cA FALSE is left out. And TRUE is 0xFF, no other value.
            Byte[] WithBasicConstraints(Byte[] Value, String Name, ECDsa Key, X509KeyUsageFlags Usage, Byte Serial)
            {
                var request = Request(Name, Key, SHA256, null);
                request.CertificateExtensions.Add(new X509Extension("2.5.29.19", Value, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(Usage, true));
                return Issue(request, RootName, SignerOf(rootKey), Serial);
            }

            Byte[] LeafWith(params Byte[] Value) => WithBasicConstraints(Value, LeafName, leafKey, X509KeyUsageFlags.DigitalSignature, 2);
            Byte[] RootWith(params Byte[] Value) => WithBasicConstraints(Value, RootName, rootKey, X509KeyUsageFlags.KeyCertSign,      1);

            Accepted(KeyJSON(leafKey, LeafWith(0x30, 0x00), RootWith(0x30, 0x03, 0x01, 0x01, 0xFF)));

            Refused(KeyJSON(leafKey, LeafWith(0x30, 0x03, 0x01, 0x01, 0x00), Root(rootKey)),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 1 of the measurement public key has an invalid basicConstraints extension!");

            Refused(KeyJSON(leafKey, LeafWith(0x30, 0x00), RootWith(0x30, 0x03, 0x01, 0x01, 0x01)),
                    MeasurementKeyProblem.InvalidKey,
                    "The certificate 2 of the measurement public key has an invalid basicConstraints extension!");

        }

        #endregion

    }

}

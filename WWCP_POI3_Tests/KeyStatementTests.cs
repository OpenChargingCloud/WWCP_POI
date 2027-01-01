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

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Proofs
{

    /// <summary>
    /// Key statements of the roaming network operator and trust anchors: an app pins the identity keys of the operator,
    /// e.g. by scanning a QR code, and trusts the signing keys a key statement names, and so the attestations of proofs
    /// (SPECIFICATION.md, section 8.6).
    /// </summary>
    [TestFixture]
    public class KeyStatementTests
    {

        #region Data

        private static readonly DateTimeOffset    T0         = DateTimeOffset.Parse("2026-10-19T12:00:00Z");
        private static readonly ChargingStation_Id S1         = ChargingStation_Id.Parse("DE*GEF*S1");

        #endregion

        #region (static) Keys(Network)

        /// <summary>
        /// The test keys of the roaming network operator: its signing key and its identity key.
        /// </summary>
        private static ((Org.BouncyCastle.Crypto.Parameters.ECPrivateKeyParameters Private, POIPublicKey Public) Signing,
                        (Org.BouncyCastle.Crypto.Parameters.ECPrivateKeyParameters Private, POIPublicKey Public) Identity) Keys(RoamingNetwork Network)

            => (TestParties.Key(TestParties.Party(Network), POIKeyKind.Signing),
                TestParties.Key(TestParties.Party(Network), POIKeyKind.Identity));

        #endregion

        #region (static) Statement(Network, SignedAt, ValidUntil)

        /// <summary>
        /// A key statement of the operator of the given network, signed with its identity key.
        /// </summary>
        private static RoamingNetworkKeyStatement Statement(RoamingNetwork  Network,
                                                            DateTimeOffset  SignedAt,
                                                            DateTimeOffset  ValidUntil)
        {

            var (_, identity) = Keys(Network);

            return RoamingNetworkKeyStatement.Create(identity.Private,
                                                     COSEAlgorithm.ES512,
                                                     1,
                                                     Network.Id,
                                                     Network.Operator!.Id,
                                                     [ identity.Public ],
                                                     SignedAt,
                                                     ValidUntil);

        }

        #endregion

        #region (static) Certificate(Network, SignedAt)

        /// <summary>
        /// The certificate of the signing key of the operator of the given network, signed with its identity key.
        /// </summary>
        private static RoamingNetworkSigningKeyCertificate Certificate(RoamingNetwork  Network,
                                                                       DateTimeOffset  SignedAt)
        {

            var (signing, identity) = Keys(Network);

            return RoamingNetworkSigningKeyCertificate.Create(identity.Private,
                                                              COSEAlgorithm.ES512,
                                                              Network.Operator!.Id,
                                                              signing.Public,
                                                              SignedAt);

        }

        #endregion

        #region (static) Commit(History, Statement, Certificates = null)

        /// <summary>
        /// Commit the given key statement and, unless null, certificates of signing keys of the operator, in one change set.
        /// </summary>
        private static RoamingNetworkCommitResult Commit(RoamingNetworkHistory  History,
                                                         JToken                 Statement,
                                                         DateTimeOffset?        CreatedAt      = null,
                                                         JArray?                Certificates   = null)

            => History.Commit(History.Head.RoamingNetwork.CreateSignedChangeSet(
                                  [ RoamingNetworkChange.UpdateProperty(History.Head.RoamingNetwork.Operator!, RoamingNetworkKeyStatement.JSONProperty, null, Statement),
                                    .. Certificates is not null
                                           ? new[] { RoamingNetworkChange.UpdateProperty(History.Head.RoamingNetwork.Operator!, RoamingNetworkSigningKeyCertificate.JSONProperty, null, Certificates) }
                                           : [] ],
                                  CreatedAt: CreatedAt ?? T0));

        #endregion

        #region (static) Attested(SignedAt, ValidUntil, out History)

        /// <summary>
        /// A history whose operator states its identity key and certifies its signing key with it, and attests its head
        /// with that signing key at the given time.
        /// </summary>
        private static RoamingNetworkHistory Attested(DateTimeOffset  SignedAt,
                                                      DateTimeOffset  ValidUntil,
                                                      DateTimeOffset  AttestedAt)
        {

            var history = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            var result  = Commit(history,
                                 Statement(history.Head.RoamingNetwork, SignedAt, ValidUntil).ToJSON(),
                                 Certificates: [ Certificate(history.Head.RoamingNetwork, SignedAt).ToJSON(Embedded: true) ]);

            Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

            var (signing, _) = Keys(history.Head.RoamingNetwork);

            history.AttestationSigners = [ new RoamingNetworkCommitSigner(signing.Private,
                                                                          signing.Public.Id,
                                                                          COSEAlgorithm.ES256,
                                                                          RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];

            Assert.That(history.TryAttest(out _, out var error, AttestedAt), Is.True, error);

            return history;

        }

        #endregion


        #region A_key_statement_is_part_of_the_content()

        [Test]
        public void A_key_statement_is_part_of_the_content()
        {

            var history      = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            var statement    = Statement  (history.Head.RoamingNetwork, T0, T0.AddDays(30));
            var certificate  = Certificate(history.Head.RoamingNetwork, T0);
            var result       = Commit(history, statement.ToJSON(), Certificates: [ certificate.ToJSON(Embedded: true) ]);

            Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

            var stated     = history.Head.RoamingNetwork.Operator!.KeyStatement;
            var (signing, identity) = Keys(history.Head.RoamingNetwork);

            Assert.That(RoamingNetwork.TryParse(history.Head.RoamingNetwork.ToJSON(), out var parsed, out var error), Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(stated,                                                                    Is.Not.Null);
                Assert.That(JToken.DeepEquals(stated!.ToJSON(), statement.ToJSON()),                   Is.True);
                Assert.That(stated.Signatures.Single().KeyId,                                                              Is.EqualTo(identity.Public.Id));
                Assert.That(stated.IdentityKeys,                                                       Is.EqualTo(new[] { identity.Public }));
                Assert.That(stated.ToJSON().ContainsKey("signingKeys"),                                Is.False, "the signing keys are certified each");
                Assert.That(stated.TryVerify([ identity.Public.Id ], null, out error),                 Is.True, error);
                Assert.That(stated.ToJSON()["@context"]!.Value<String>(),                              Is.EqualTo("https://open.charging.cloud/contexts/wwcp/roamingNetwork/keyStatement/v3"));
                Assert.That(JToken.DeepEquals(parsed!.Operator!.KeyStatement!.ToJSON(), statement.ToJSON()),  Is.True);

                Assert.That(history.Head.RoamingNetwork.Operator!.SigningKeyCertificates.Single().SigningKey,  Is.EqualTo(signing.Public));
                Assert.That(certificate.ToJSON()["@context"]!.Value<String>(),                         Is.EqualTo("https://open.charging.cloud/contexts/wwcp/roamingNetwork/signingKeyCertificate/v2"));
                Assert.That(certificate.TryVerify([ identity.Public ], out var certifiedBy, out error, [ identity.Public.Id ]),  Is.True, error);
                Assert.That(certifiedBy,                                                               Is.EqualTo(identity.Public));
                Assert.That(JToken.DeepEquals(parsed.Operator.SigningKeyCertificates.Single().ToJSON(), certificate.ToJSON()),  Is.True);
            }

        }

        #endregion

        #region A_key_statement_is_verified_at_a_time()

        [Test]
        public void A_key_statement_is_verified_at_a_time()
        {

            var network    = StationProofTests.NewNetwork();
            var statement  = Statement(network, T0, T0.AddDays(30));
            var (_, identity) = Keys(network);

            using (Assert.EnterMultipleScope())
            {

                // Without a time only its signatures, e.g. as part of the content.
                Assert.That(statement.TryVerify([ identity.Public.Id ], null, out var error),                                Is.True, error);

                Assert.That(statement.TryVerify([ identity.Public.Id ], null, out error, At: T0),                           Is.True, error);
                Assert.That(statement.TryVerify([ identity.Public.Id ], null, out error, At: T0.AddDays(30)),               Is.True, error);

                Assert.That(statement.TryVerify([ identity.Public.Id ], null, out error, At: T0.AddMilliseconds(-1)),       Is.False);
                Assert.That(error,                                                                                           Does.Contain("is not valid at 2026-10-19T11:59:59.999Z"));

                Assert.That(statement.TryVerify([ identity.Public.Id ], null, out error, At: T0.AddDays(30).AddSeconds(1)), Is.False);
                Assert.That(error,                                                                                           Does.Contain("is valid until 2026-11-18T12:00:00.000Z"));

                // The signatures first: an untrusted statement is refused for them, whenever it is valid.
                Assert.That(statement.TryVerify([ "ab".PadRight(64, 'c') ], null, out error, At: T0),                        Is.False);
                Assert.That(error,                                                                                           Does.Contain("not trusted"));

            }

        }

        #endregion

        #region A_key_statement_not_of_the_operator_is_refused()

        [Test]
        public void A_key_statement_not_of_the_operator_is_refused()
        {

            var history              = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            var network              = history.Head.RoamingNetwork;
            var (signing, identity)  = Keys(network);
            var other                = TestParties.Key(TestParties.Party(ChargingStationOperator_Id.Parse("DE*GEF")), POIKeyKind.Identity);

            RoamingNetworkKeyStatement Signed(Org.BouncyCastle.Crypto.AsymmetricKeyParameter  Key,
                                              COSEAlgorithm                                  Algorithm,
                                              RoamingNetwork_Id?                             NetworkId     = null)

                => RoamingNetworkKeyStatement.Create(Key, Algorithm, 1, NetworkId ?? network.Id, network.Operator!.Id, [ identity.Public ], T0, T0.AddDays(30));

            JArray Certified(POIPublicKey                                   SigningKey,
                             Org.BouncyCastle.Crypto.AsymmetricKeyParameter  By)

                => [ RoamingNetworkSigningKeyCertificate.Create(By, COSEAlgorithm.ES512, network.Operator!.Id, SigningKey, T0).ToJSON(Embedded: true) ];

            var bySigningKey   = Signed(signing.Private,  COSEAlgorithm.ES256);
            var byOtherParty   = Signed(other.Private,    COSEAlgorithm.ES512);
            var otherNetwork   = Signed(identity.Private, COSEAlgorithm.ES512, RoamingNetwork_Id.Parse("rn2"));
            var valid          = Signed(identity.Private, COSEAlgorithm.ES512);

            var tampered       = (JObject) Statement(network, T0, T0.AddDays(30)).ToJSON();
            tampered["validUntil"] = T0.AddYears(10).ToISO8601();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(() => Commit(history, bySigningKey.ToJSON()),  Throws.ArgumentException.With.Message.Contains("identity keys"));
                Assert.That(() => Commit(history, byOtherParty.ToJSON()),  Throws.ArgumentException.With.Message.Contains("identity keys"));
                Assert.That(() => Commit(history, otherNetwork.ToJSON()),  Throws.ArgumentException.With.Message.Contains("rn2"));
                Assert.That(() => Commit(history, valid.ToJSON(), Certificates: Certified(signing.Public, other.Private)),     Throws.ArgumentException.With.Message.Contains("is not given"));
                Assert.That(() => Commit(history, tampered),               Throws.ArgumentException.With.Message.Contains("identity keys"));
                Assert.That(history.Head.RoamingNetwork.Operator!.KeyStatement,  Is.Null);
            }

        }

        #endregion

        #region A_proof_verifies_against_pinned_identity_keys()

        [Test]
        public void A_proof_verifies_against_pinned_identity_keys()
        {

            var history              = Attested(T0, T0.AddDays(30), T0.AddDays(1));
            var (signing, identity)  = Keys(history.Head.RoamingNetwork);
            var at                   = T0.AddDays(1).AddMinutes(1);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out var error, At: at), Is.True, error);
            Assert.That(RoamingNetworkProof.TryParse(proof!.ToJSON().ToString(), out var read, out error), Is.True, error);

            // An attestation of a signing key no identity key of the operator certifies.
            var byOther   = StationProofTests.OtherSigner.Attest(history.RoamingNetworkId, history.Head.Commit.Id, history.Head.Commit.Revision,
                                                                 history.Head.RoamingNetwork.EffectiveTreeETag(ETagHashAlgorithm.SHA256), T0.AddDays(1), T0.AddDays(1).AddMinutes(15));
            var unstated  = new RoamingNetworkProof(read!.HashAlgorithm, read.RoamingNetwork, read.CommitId, read.Revision, [ byOther ]);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(read.TryGetKeyStatement(out var keyStatement, out _, out error),                Is.True, error);
                Assert.That(read.TryGetSigningKeyCertificates(out var certificates, out error),             Is.True, error);
                Assert.That(certificates.Single().SigningKey,                                               Is.EqualTo(signing.Public));

                Assert.That(read.Verify([ identity.Public.Id ], out var attestation, out error, at),        Is.True, error);
                Assert.That(attestation!.KeyId,                                                             Is.EqualTo(signing.Public.Id));

                Assert.That(read.Verify([ signing.Public.Id ], out _, out error, at),                       Is.False, "a signing key is no identity key");
                Assert.That(read.Verify([ new String('0', 64) ], out _, out error, at),                     Is.False, "an identity key not pinned");
                Assert.That(read.Verify([ identity.Public.Id ], out _, out error, T0.AddDays(31)),          Is.False, "after the key statement");
                Assert.That(unstated.Verify([ identity.Public.Id ], out _, out error, at),                  Is.False, "a signing key without a certificate");
            }

        }

        #endregion

        #region A_proof_takes_no_key_statement_and_no_certificate_of_another_operator()

        /// <summary>
        /// The key statement and the certificates of signing keys a proof gives are those of the roaming network operator it
        /// gives: a statement or a certificate its holders made for another operator, e.g. of another roaming network sharing
        /// them, is none of it (csharp-review 19, WWCPPOIConformanceTests D6). Each proof here is attested anew over what it
        /// gives, by the signing key of the operator.
        /// </summary>
        [Test]
        public void A_proof_takes_no_key_statement_and_no_certificate_of_another_operator()
        {

            var history              = Attested(T0, T0.AddDays(30), T0.AddDays(1));
            var network              = history.Head.RoamingNetwork;
            var (signing, identity)  = Keys(network);
            var at                   = T0.AddDays(1).AddMinutes(1);
            var other                = RoamingNetworkOperator_Id.Parse("DE*XYZ");
            var signer               = new RoamingNetworkCommitSigner(signing.Private, signing.Public.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out var error, At: at), Is.True, error);

            RoamingNetworkProof With(RoamingNetworkKeyStatement Statement, RoamingNetworkSigningKeyCertificate Certificate)
            {

                var json = (JObject) proof!.RoamingNetwork.DeepClone();

                json["operator"]![RoamingNetworkKeyStatement.JSONProperty]           = Statement.ToJSON();
                json["operator"]![RoamingNetworkSigningKeyCertificate.JSONProperty]  = new JArray(Certificate.ToJSON(Embedded: true));

                Assert.That(new RoamingNetworkProof(proof.HashAlgorithm, json, proof.CommitId, proof.Revision).TryCalculateETag(out var eTag, out var eTagError), Is.True, eTagError);

                return new RoamingNetworkProof(proof.HashAlgorithm, json, proof.CommitId, proof.Revision,
                                               [ signer.Attest(history.RoamingNetworkId, history.Head.Commit.Id, history.Head.Commit.Revision, eTag, T0.AddDays(1), T0.AddDays(1).AddMinutes(15)) ]);

            }

            var ofOther  = RoamingNetworkKeyStatement.Create(identity.Private, COSEAlgorithm.ES512, 1, network.Id, other, [ identity.Public ], T0, T0.AddDays(30));
            var forOther = RoamingNetworkSigningKeyCertificate.Create(identity.Private, COSEAlgorithm.ES512, other, signing.Public, T0);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(With(Statement(network, T0, T0.AddDays(30)), Certificate(network, T0)).Verify([ identity.Public.Id ], out _, out error, at),  Is.True, error);

                Assert.That(With(ofOther, Certificate(network, T0)).Verify([ identity.Public.Id ], out _, out error, at),                                   Is.False);
                Assert.That(error,                                                                                                                         Is.EqualTo($"The key statement is one of the roaming network operator 'DE*XYZ', not of '{network.Operator!.Id}'!"));

                Assert.That(With(Statement(network, T0, T0.AddDays(30)), forOther).Verify([ identity.Public.Id ], out _, out error, at),                    Is.False, "a signing key certified for another operator");

            }

        }

        #endregion

        #region A_certificate_given_otherwise_than_it_was_signed_is_refused()

        /// <summary>
        /// A certificate of a signing key given otherwise than it was signed is refused as it is read, though what it was
        /// signed as would verify (SPECIFICATION.md, section 8.6).
        /// </summary>
        [Test]
        public void A_certificate_given_otherwise_than_it_was_signed_is_refused()
        {

            var (signing, identity)  = Keys(RoamingNetworkHistory.Start(StationProofTests.NewNetwork()).Head.RoamingNetwork);
            var signed               = RoamingNetworkSigningKeyCertificate.Create(identity.Private, COSEAlgorithm.ES512, RoamingNetworkOperator_Id.Parse("1"), signing.Public, T0);

            String? RefusalOf(Action<JObject> Change, Boolean Embedded = false)
            {

                var json = signed.ToJSON(Embedded);
                Change(json);

                if (!RoamingNetworkSigningKeyCertificate.TryParse(json, out var certificate, out var error))
                {
                    Assert.That(certificate,  Is.Null);
                    return error;
                }

                Assert.That(certificate.TryVerify([ identity.Public ], out _, out var invalid),  Is.True, invalid);
                return null;

            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(RefusalOf(json => { }),                                                          Is.Null);
                Assert.That(RefusalOf(json => { }, Embedded: true),                                          Is.Null);
                Assert.That(RefusalOf(json => json["signingKey"]!["@context"] = POIPublicKey.JSONLDContext),  Is.Null);

                Assert.That(RefusalOf(json => json["colour"]                   = "blue"),  Is.EqualTo("A certificate of a signing key must not name the property 'colour'!"));
                Assert.That(RefusalOf(json => json["signingKey"]!["colour"]    = "blue"),  Is.EqualTo("A signing key certificate requires the signingKey it certifies!"));
                Assert.That(RefusalOf(json => json["roamingNetworkOperatorId"] = 1),       Is.EqualTo("Invalid 'roaming network operator identification'!"));
                Assert.That(RefusalOf(json => json["roamingNetworkOperatorId"] = " 1 "),   Is.EqualTo("Invalid 'roaming network operator identification'!"));

            }

        }

        #endregion

        #region The_identity_keys_of_a_key_statement_name_no_usages()

        /// <summary>
        /// No key statement is made of an identity key naming usages, as no reader would take it (SPECIFICATION.md, sections
        /// 4.1 and 8.6).
        /// </summary>
        [Test]
        public void The_identity_keys_of_a_key_statement_name_no_usages()
        {

            var network        = RoamingNetworkHistory.Start(StationProofTests.NewNetwork()).Head.RoamingNetwork;
            var (_, identity)  = Keys(network);
            var withUsages     = POIPublicKey.From(identity.Private, Usages: [ POIKeyUsages.Party ]);

            Assert.That(() => RoamingNetworkKeyStatement.Create(identity.Private, COSEAlgorithm.ES512, 1, network.Id, network.Operator!.Id, [ withUsages ], T0, T0.AddDays(30)),
                        Throws.ArgumentException.With.Message.Contains("names no usages"));

        }

        #endregion

        #region A_proof_whose_operator_names_its_keys_otherwise_than_the_content_is_refused()

        /// <summary>
        /// The operator a proof gives names each of its identity keys once and no signing keys, as those are the ones its
        /// certificates certify (SPECIFICATION.md, sections 2, 4.1 and 8.6), also where the proof is attested as it is given.
        /// </summary>
        [Test]
        public void A_proof_whose_operator_names_its_keys_otherwise_than_the_content_is_refused()
        {

            var history              = Attested(T0, T0.AddDays(30), T0.AddDays(1));
            var (signing, identity)  = Keys(history.Head.RoamingNetwork);
            var at                   = T0.AddDays(1).AddMinutes(1);
            var signer               = new RoamingNetworkCommitSigner(signing.Private, signing.Public.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out var error, At: at), Is.True, error);

            RoamingNetworkProof With(Action<JObject> Change)
            {

                var json  = (JObject) proof!.RoamingNetwork.DeepClone();

                Change((JObject) json["operator"]!);

                Assert.That(new RoamingNetworkProof(proof.HashAlgorithm, json, proof.CommitId, proof.Revision).TryCalculateETag(out var eTag, out var eTagError), Is.True, eTagError);

                return new RoamingNetworkProof(proof.HashAlgorithm, json, proof.CommitId, proof.Revision,
                                               [ signer.Attest(history.RoamingNetworkId, history.Head.Commit.Id, history.Head.Commit.Revision, eTag, T0.AddDays(1), T0.AddDays(1).AddMinutes(15)) ]);

            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(With(json => { }).Verify([ identity.Public.Id ], out _, out error, at),   Is.True, error);

                var twice = With(json => ((JArray) json["identityKeys"]!).Add(json["identityKeys"]![0]!.DeepClone()));

                Assert.That(twice.Verify([ identity.Public.Id ], out _, out error, at),               Is.False);
                Assert.That(error,                                                                    Is.EqualTo("A key of the identity keys of the roaming network operator must not be given twice!"));
                Assert.That(twice.TryGetKeyStatement(out var statement, out _, out _),                Is.False);
                Assert.That(statement,                                                                Is.Null);

                foreach (var signingKeys in new JToken[] { new JArray(signing.Public.ToJSON(Embedded: true)), new JArray(), JValue.CreateNull() })
                {
                    Assert.That(With(json => json["signingKeys"] = signingKeys).Verify([ identity.Public.Id ], out _, out error, at),  Is.False, signingKeys.ToString());
                    Assert.That(error,                                                                Is.EqualTo("The signing keys of a roaming network operator are those of its signingKeyCertificates!"));
                }

            }

        }

        #endregion

        #region An_attestation_counts_while_its_key_is_valid()

        /// <summary>
        /// The signing key of an attestation must be valid when it was signed and when the proof is verified: its signedAt
        /// is the choice of its signer, so a key that ended does not attest by a signedAt within its validity
        /// (SPECIFICATION.md, sections 8.5 and 8.6; WWCP_POI.TS, docs/csharp-review.md, finding 7).
        /// </summary>
        [Test]
        public void An_attestation_counts_while_its_key_is_valid()
        {

            var history              = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            var network              = history.Head.RoamingNetwork;
            var (signing, identity)  = Keys(network);
            var attestedAt           = T0.AddDays(1);

            // The signing key ends five minutes after it attested, within the validity of the attestation.
            var ending               = new POIPublicKey(signing.Public.Key, NotAfter: attestedAt.AddMinutes(5));
            var certificate          = RoamingNetworkSigningKeyCertificate.Create(identity.Private, COSEAlgorithm.ES512, network.Operator!.Id, ending, T0);
            var result               = Commit(history, Statement(network, T0, T0.AddDays(30)).ToJSON(), Certificates: [ certificate.ToJSON(Embedded: true) ]);

            Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

            history.AttestationSigners = [ new RoamingNetworkCommitSigner(signing.Private,
                                                                          ending.Id,
                                                                          COSEAlgorithm.ES256,
                                                                          RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];

            Assert.That(history.TryAttest(out var attestations, out var error, attestedAt),                             Is.True, error);
            Assert.That(attestations!.Single().ValidUntil,                                                              Is.EqualTo(attestedAt.AddMinutes(15)));
            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out error, At: attestedAt.AddMinutes(1)),  Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(proof!.Verify([ identity.Public.Id ], out _, out error, attestedAt.AddMinutes(1)),  Is.True, error);
                Assert.That(proof.Verify([ identity.Public.Id ], out _, out error, attestedAt.AddMinutes(5)),   Is.True, error);
                Assert.That(proof.Verify([ identity.Public.Id ], out _, out error, attestedAt.AddMinutes(6)),   Is.False, "the attestation is valid, its key no longer");
                Assert.That(error,                                                                              Does.Contain("No valid attestation of a trusted key"));
            }

        }

        #endregion

        #region A_proof_gives_the_texts_to_show()

        /// <summary>
        /// A proof gives the name and description of the roaming network and the name of its operator from its root,
        /// which the attestations cover: those to show, unlike the texts of a trust anchor, which are not trusted; a text
        /// of the trust anchor differing from them is told.
        /// </summary>
        [Test]
        public void A_proof_gives_the_texts_to_show()
        {

            var json      = StationProofTests.NewNetwork().ToJSON(IncludeETags: false);
            json["name"]                   = new JObject(new JProperty("en", "Example"), new JProperty("de", "Beispiel"));
            json["description"]            = new JObject(new JProperty("en", "Charging stations of the examples"));
            ((JObject) json["operator"]!)["name"] = new JObject(new JProperty("en", "Example Operator"));

            Assert.That(RoamingNetwork.TryParse(json, out var network, out var error), Is.True, error);

            var history   = RoamingNetworkHistory.Start(network!);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out error), Is.True, error);

            var url       = URL.Parse($"https://hub.example/poi/RNs/{network!.Id}");
            var keyId     = Keys(network).Identity.Public.Id;

            RoamingNetworkTrustAnchor Anchor(ImmutableI18NString? Name, ImmutableI18NString? Description = null)
                => new (network.Id, [ url ], [ keyId ], 1, Name, Description);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(proof!.RoamingNetworkName.       ToJSON().ToString(Newtonsoft.Json.Formatting.None),  Is.EqualTo("{\"en\":\"Example\",\"de\":\"Beispiel\"}"));
                Assert.That(proof.RoamingNetworkDescription. ToJSON().ToString(Newtonsoft.Json.Formatting.None),  Is.EqualTo("{\"en\":\"Charging stations of the examples\"}"));
                Assert.That(proof.RoamingNetworkOperatorName.ToJSON().ToString(Newtonsoft.Json.Formatting.None),  Is.EqualTo("{\"en\":\"Example Operator\"}"));

                Assert.That(proof.TrustAnchorTextMismatch(Anchor(null)),                                                         Is.Null, "an anchor without texts");
                Assert.That(proof.TrustAnchorTextMismatch(Anchor(ImmutableI18NString.Create(Languages.de, "Beispiel"))),         Is.Null, "one language of the name");
                Assert.That(proof.TrustAnchorTextMismatch(Anchor(network.Name, network.Description)),                            Is.Null);

                Assert.That(proof.TrustAnchorTextMismatch(Anchor(ImmutableI18NString.Create(Languages.en, "Free Charging"))),    Does.Contain("shows the name 'Free Charging' (en)").And.Contain("which is 'Example' in the proof"));
                Assert.That(proof.TrustAnchorTextMismatch(Anchor(ImmutableI18NString.Create(Languages.fr, "Exemple"))),          Does.Contain("which has no name in this language in the proof"));
                Assert.That(proof.TrustAnchorTextMismatch(Anchor(network.Name, ImmutableI18NString.Create(Languages.en, "Other"))),  Does.Contain("shows the description 'Other'"));

            }

        }

        #endregion

        #region A_trust_anchor_is_a_URI_for_a_QR_code()

        [Test]
        public void A_trust_anchor_is_a_URI_for_a_QR_code()
        {

            var id      = new String('a', 64);
            var anchor  = new RoamingNetworkTrustAnchor(RoamingNetwork_Id.Parse("rn1"), [ URL.Parse("https://hub.example/poi/RNs/rn1") ], [ id, new String('b', 64) ]);
            var uri     = anchor.ToURL();

            using (Assert.EnterMultipleScope())
            {

                Assert.That(uri,                                                                     Is.EqualTo($"https://hub.example/poi/RNs/rn1?keys={id},{new String('b', 64)}"));
                Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse(uri), out var parsed, out var error),  Is.True, error);
                Assert.That(parsed!.Id.ToString(),                                                   Is.EqualTo("rn1"));
                Assert.That(parsed.Keys,                                                             Is.EqualTo(anchor.Keys));
                Assert.That(parsed.URLs,                                                             Is.EqualTo(new[] { URL.Parse("https://hub.example/poi/RNs/rn1") }));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse("https://hub.example/poi/RNs/rn1"),                      out _, out _),  Is.False, "no identity keys");
                Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse("https://hub.example/poi/RNs/rn1?keys=ABC"),     out _, out _),  Is.False, "not a thumbprint");
                Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse($"https://hub.example/poi/CSOs/rn1?keys={id}"),  out _, out _),  Is.False, "not a roaming network");
                Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse($"ftp://hub.example/poi/RNs/rn1?keys={id}"),    out _, out _),  Is.False, "neither http nor https");

            }

        }

        #endregion

        #region A_trust_anchor_names_its_URLs_as_every_verifier_reads_them(Host, Refusal)

        private const String  NotASCII       = "The host of the URL '…' of a trust anchor must be written in ASCII, an internationalized one in Punycode, 'xn--…'!";
        private const String  NotAllowed     = "The URL '…' of a trust anchor must not contain white space, control characters or a backslash!";
        private const String  NamesAUser     = "The URL '…' of a trust anchor must not name user information!";
        private const String  NoHostOrPort   = "The URL '…' of a trust anchor must name a valid host and, if any, a port from 1 to 65535!";

        /// <summary>
        /// The host of a URL of a trust anchor is written in ASCII, an internationalized one in Punycode, its port is one, and
        /// nowhere are white space, control characters or a backslash (SPECIFICATION.md, section 8.6), in each form of a trust
        /// anchor. It names no user, and a host whose last label is a number is an IPv4 address, as the end of an IPv6 address
        /// with dots is one. Also the Kelvin sign, which is a "k" where the case is ignored, is refused. Beside the host a
        /// URL may hold other characters.
        /// </summary>
        [TestCase("hub.example",                    null)]
        [TestCase("hub.example.",                   null)]
        [TestCase("xn--bcher-kva.example",          null)]
        [TestCase("XN--Bcher-KVA.example:8443",     null)]
        [TestCase("hub.example:1",                  null)]
        [TestCase("hub.example:65535",              null)]
        [TestCase("127.0.0.1",                      null)]
        [TestCase("0.0.0.0",                        null)]
        [TestCase("255.255.255.255:8443",           null)]
        [TestCase("192.0.2.1.",                     null)]
        [TestCase("1.example",                      null)]
        [TestCase("192.0.2.01.example",             null)]
        [TestCase("mirror.1a",                      null)]
        [TestCase("mirror.0xg",                     null)]
        [TestCase("hub.example/a@b",                null)]
        [TestCase("[2001:db8::1]",                  null)]
        [TestCase("[2001:db8::1]:8443",             null)]
        [TestCase("[::ffff:192.0.2.1]",             null)]
        [TestCase("[64:ff9b::0.0.0.0]:8443",        null)]
        [TestCase("mirror.0x.example",              null)]
        [TestCase("hub.example/bücher",             null)]
        [TestCase("hub.example/a%20b%5C",           null)]
        [TestCase("bücher.example",                 NotASCII)]
        [TestCase("BÜCHER.example:8443",            NotASCII)]
        [TestCase("straße.example",                 NotASCII)]
        [TestCase("b%C3%BCcher.example",            NotASCII)]
        [TestCase("%68ub.example",                  NotASCII)]
        [TestCase("\u212Aub.example",               NotASCII)]
        [TestCase("hub\u3002example",               NotASCII)]
        [TestCase("user@hub.example",               NamesAUser)]
        [TestCase("user:secret@hub.example",        NamesAUser)]
        [TestCase("@hub.example",                   NamesAUser)]
        [TestCase("hub.example@evil.example",       NamesAUser)]
        [TestCase("hub.example:8443@evil.example",  NamesAUser)]
        [TestCase("user@\u212Aub.example",          NamesAUser)]
        [TestCase("user@256.1.1.1",                 NamesAUser)]
        [TestCase("us er@hub.example",              NotAllowed)]
        [TestCase("256.1.1.1",                      NoHostOrPort)]
        [TestCase("256.1.1.1:8443",                 NoHostOrPort)]
        [TestCase("256.1.1.1.",                     NoHostOrPort)]
        [TestCase("1.1.1.256",                      NoHostOrPort)]
        [TestCase("192.0.2.01",                     NoHostOrPort)]
        [TestCase("192.0.2.010",                    NoHostOrPort)]
        [TestCase("192.0.2",                        NoHostOrPort)]
        [TestCase("1.2.3.4.5",                      NoHostOrPort)]
        [TestCase("3221225985",                     NoHostOrPort)]
        [TestCase("0xC0000201",                     NoHostOrPort)]
        [TestCase("192.0.2.0X1",                    NoHostOrPort)]
        [TestCase("mirror.1",                       NoHostOrPort)]
        [TestCase("mirror.1.",                      NoHostOrPort)]
        [TestCase("mirror.0x",                      NoHostOrPort)]
        [TestCase("mirror.0X.",                     NoHostOrPort)]
        [TestCase("mirror.0x:8443",                 NoHostOrPort)]
        [TestCase("0x",                             NoHostOrPort)]
        [TestCase("[::ffff:192.0.2.01]",            NoHostOrPort)]
        [TestCase("[::ffff:00.0.0.0]",              NoHostOrPort)]
        [TestCase("[::ffff:192.0.2.01]:8443",       NoHostOrPort)]
        [TestCase("[::ffff:192.0.2.256]",           NoHostOrPort)]
        [TestCase("[::192.0.2.1:192.0.2.1]",        NoHostOrPort)]
        [TestCase("[fe80::1%25eth0]",               NoHostOrPort)]
        [TestCase("hub..example",                   NoHostOrPort)]
        [TestCase(".hub.example",                   NoHostOrPort)]
        [TestCase("hub.example..",                  NoHostOrPort)]
        [TestCase("a_b.example",                    NoHostOrPort)]
        [TestCase("-a.example",                     NoHostOrPort)]
        [TestCase("",                               NoHostOrPort)]
        [TestCase("2001:db8::1",                    NoHostOrPort)]
        [TestCase("[2001:db8::1",                   NoHostOrPort)]
        [TestCase("[2001:db8::1]x",                 NoHostOrPort)]
        [TestCase("hub.example:",                   NoHostOrPort)]
        [TestCase("hub.example:0",                  NoHostOrPort)]
        [TestCase("hub.example:08443",              NoHostOrPort)]
        [TestCase("hub.example:65536",              NoHostOrPort)]
        [TestCase("hub.example:99999",              NoHostOrPort)]
        [TestCase("hub.example:+80",                NoHostOrPort)]
        [TestCase("hub.example:8a",                 NoHostOrPort)]
        [TestCase("hub.example/a b",                NotAllowed)]
        [TestCase("hub.example/a\tb",               NotAllowed)]
        [TestCase("hub.example/a\nb",               NotAllowed)]
        [TestCase("hub.example/a\u0001b",           NotAllowed)]
        [TestCase("hub.example/a\u007Fb",           NotAllowed)]
        [TestCase("hub.example/a\u0085b",           NotAllowed)]
        [TestCase("hub.example/a\u00A0b",           NotAllowed)]
        [TestCase("hub.example/a\u2003b",           NotAllowed)]
        [TestCase("hub.example/a\uFEFFb",           NotAllowed)]
        [TestCase("hub.example/a\\b",               NotAllowed)]
        [TestCase("hub.example\\a",                 NotAllowed)]
        [TestCase("hub.example: 80",                NotAllowed)]
        [TestCase("hub .example",                   NotAllowed)]
        public void A_trust_anchor_names_its_URLs_as_every_verifier_reads_them(String Host, String? Refusal)
        {

            var taken     = Refusal is null;
            var id        = new String('a', 64);
            var url       = $"https://{Host}/RNs/rn1";
            var good      = new RoamingNetworkTrustAnchor(RoamingNetwork_Id.Parse("rn1"), [ URL.Parse("https://mirror.example/RNs/rn1") ], [ id ]);

            var json      = good.ToJSON();
            ((JArray) json["urls"]!).Add(url);

            var cbor      = new CBORMap();
            foreach (var (key, value) in good.ToCBOR().AsMap())
                cbor.Add(key, key.TryGetText(out var name) && name == "urls"
                                  ? CBORValue.FromArray([ .. value.AsArray(), CBORValue.FromText(url) ])
                                  : value);

            CBORValue map = cbor;
            var qrCode    = RoamingNetworkTrustAnchor.QRCodePrefix + map.ToByteArray(CBORWriterOptions.Canonical).ToBase45();

            var refusal   = Refusal?.Replace("'…'", $"'{url}'");

            void Check(Boolean Parsed, RoamingNetworkTrustAnchor? TrustAnchor, String? Error, String Form)
            {
                Assert.That(Parsed,  Is.EqualTo(taken), $"{Form}: {Error}");
                Assert.That(Error,   Is.EqualTo(refusal), Form);
                if (taken)
                    Assert.That(TrustAnchor!.URLs.Select(also => also.ToString()),  Does.Contain(url), Form);
            }

            using (Assert.EnterMultipleScope())
            {

                Check(RoamingNetworkTrustAnchor.TryParse(json,                                                      out var anchor, out var error),  anchor, error, "JSON");
                Check(RoamingNetworkTrustAnchor.TryParse(map,                                                       out anchor,     out error),      anchor, error, "CBOR");
                Check(RoamingNetworkTrustAnchor.TryParse(qrCode,                                                    out anchor,     out error),      anchor, error, "QR code");
                Check(RoamingNetworkTrustAnchor.TryParse($"{good.ToURL()}&alsoAt={Uri.EscapeDataString(url)}",      out anchor,     out error),      anchor, error, "alsoAt");

                // As the preferred URL the text names the keys as well.
                Assert.That(RoamingNetworkTrustAnchor.TryParse($"{url}?keys={id}",                                  out anchor,     out error),      Is.EqualTo(taken), error);
                if (!taken)
                    Assert.That(error,  Is.EqualTo(refusal!.Replace(url, $"{url}?keys={id}")));

                // What the URL type of Hermod takes.
                if (URL.TryParse(url, out var parsed))
                    Assert.That(() => new RoamingNetworkTrustAnchor(good.Id, [ parsed ], [ id ]),
                                taken ? Throws.Nothing : Throws.ArgumentException.With.Message.EqualTo(refusal));

            }

        }

        #endregion

        #region A_trust_anchor_names_its_roaming_network_as_written(Id, URL, AlsoAt, Refusal)

        /// <summary>
        /// The roaming network of a trust anchor is written alike in its @id and in each of its URLs, compared as written:
        /// not without case, nor trimmed, the escapes of a URL read; a broken escape names none (SPECIFICATION.md, section
        /// 8.6).
        /// </summary>
        [TestCase("rn1",     "rn1",        "rn1",     null)]
        [TestCase("rn1",     "%72n1",      "rn1",     null)]
        [TestCase("RN1",     "RN1",        "RN1",     null)]
        [TestCase("r\u00FC", "r%C3%BC",    "r%c3%bc", null)]
        [TestCase("\U0001F50C", "\U0001F50C", "%F0%9F%94%8C", null)]
        [TestCase("RN1",     "rn1",        "rn1",     "The trust anchor of the roaming network 'RN1' names the URL of 'rn1'!")]
        [TestCase(" rn1 ",   "rn1",        "rn1",     "The trust anchor of the roaming network ' rn1 ' names the URL of 'rn1'!")]
        [TestCase("rn1",     "rn1",        "RN1",     "The URLs of a trust anchor name one roaming network, not 'rn1' and 'RN1'!")]
        [TestCase("rn1",     "rn1",        "rn1%20",  "The URLs of a trust anchor name one roaming network, not 'rn1' and 'rn1 '!")]
        [TestCase("rn1",     "rn1%20",     "rn1%20",  "The URL 'https://hub.example/RNs/rn1%20' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        [TestCase("rn%1",    "rn%1",       "rn%1",    "The URL 'https://hub.example/RNs/rn%1' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        [TestCase("rn%",     "rn%",        "rn%",     "The URL 'https://hub.example/RNs/rn%' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        [TestCase("rn%+1",   "rn%+1",      "rn%+1",   "The URL 'https://hub.example/RNs/rn%+1' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        [TestCase("rn%FF",   "rn%FF",      "rn%FF",   "The URL 'https://hub.example/RNs/rn%FF' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        [TestCase("rn%C3",   "rn%C3",      "rn%C3",   "The URL 'https://hub.example/RNs/rn%C3' of a trust anchor is not the one of a roaming network, ~/RNs/{RN_Id}, without a query!")]
        public void A_trust_anchor_names_its_roaming_network_as_written(String Id, String InURL, String InFurtherURL, String? Refusal)
        {

            var url      = $"https://hub.example/RNs/{InURL}";
            var further  = $"https://mirror.example/RNs/{InFurtherURL}";
            var key      = new String('a', 64);

            var json     = new JObject(new JProperty("@id",   Id),
                                       new JProperty("urls",  new JArray(url, further)),
                                       new JProperty("keys",  new JArray(key)));

            CBORValue cbor = CBORValue.FromMap([
                                 new (CBORValue.FromText("@id"),   CBORValue.FromText(Id)),
                                 new (CBORValue.FromText("urls"),  CBORValue.FromArray([ CBORValue.FromText(url), CBORValue.FromText(further) ])),
                                 new (CBORValue.FromText("keys"),  CBORValue.FromArray([ CBORValue.FromBytes(Convert.FromHexString(key)) ]))
                             ]);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(RoamingNetworkTrustAnchor.TryParse(json, out var anchor, out var error),  Is.EqualTo(Refusal is null), error);
                Assert.That(error,               Is.EqualTo(Refusal));
                if (Refusal is null)
                    Assert.That(anchor!.Id.ToString(),  Is.EqualTo(Id));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(RoamingNetworkTrustAnchor.QRCodePrefix + cbor.ToByteArray(CBORWriterOptions.Canonical).ToBase45(), out _, out error),  Is.EqualTo(Refusal is null), error);
                Assert.That(error,               Is.EqualTo(Refusal));

            }

        }

        #endregion

        #region A_trust_anchor_names_its_roaming_network_and_shows_it_by_texts()

        /// <summary>
        /// The @id of a trust anchor is a text, and its name and description are texts in languages: no number is read as
        /// one, none is left out without a word.
        /// </summary>
        [Test]
        public void A_trust_anchor_names_its_roaming_network_and_shows_it_by_texts()
        {

            const String notShown  = "The name and the description of a trust anchor are multilingual texts!";

            JObject Anchor(params JProperty[] Others)
                => new ([ new JProperty("@id",   "1"),
                          new JProperty("urls",  new JArray("https://hub.example/RNs/1")),
                          new JProperty("keys",  new JArray(new String('a', 64))),
                          .. Others ]);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(RoamingNetworkTrustAnchor.TryParse(Anchor(new JProperty("name", new JObject(new JProperty("en", "One")))), out var anchor, out var error),  Is.True, error);
                Assert.That(anchor!.Name.ToJSON().ToString(Newtonsoft.Json.Formatting.None),  Is.EqualTo("{\"en\":\"One\"}"));

                foreach (var id in new JToken[] { 1, true, new JObject() })
                {
                    var json     = Anchor();
                    json["@id"]  = id;
                    Assert.That(RoamingNetworkTrustAnchor.TryParse(json, out _, out error),  Is.False);
                    Assert.That(error,  Is.EqualTo("The roaming network of a trust anchor must be a text!"));
                }

                foreach (var property in new[] { "name", "description" })
                    foreach (var text in new JToken[] { 1, true, JValue.CreateNull(), new JObject() })
                    {
                        Assert.That(RoamingNetworkTrustAnchor.TryParse(Anchor(new JProperty(property, new JObject(new JProperty("de", "Eins"), new JProperty("en", text)))), out _, out error),  Is.False);
                        Assert.That(error,  Is.EqualTo(notShown), $"{property} {text}");
                    }

            }

        }

        #endregion

        #region The_QR_code_of_a_trust_anchor_is_deterministic_CBOR()

        /// <summary>
        /// A trust anchor has one QR code: CBOR written otherwise, its keys in another order, a number or a length longer
        /// than needed, is refused (SPECIFICATION.md, section 8.6).
        /// </summary>
        [Test]
        public void The_QR_code_of_a_trust_anchor_is_deterministic_CBOR()
        {

            var anchor  = new RoamingNetworkTrustAnchor(RoamingNetwork_Id.Parse("rn1"), [ URL.Parse("https://hub.example/RNs/rn1") ], [ new String('a', 64), new String('b', 64) ], 2);
            Assert.That(anchor.ToQRCode()[RoamingNetworkTrustAnchor.QRCodePrefix.Length..].TryParseBASE45(out var bytes, out _),  Is.True);

            // Its minConsensus, the last value of the map: 2 as 0x02, or as 0x1802.
            var quorum  = "minConsensus"u8;
            var at      = bytes.AsSpan().IndexOf(quorum) + quorum.Length;
            Assert.That(bytes![at],  Is.EqualTo(2));
            Byte[] longer     = [ .. bytes[..at], 0x18, 0x02, .. bytes[(at + 1)..] ];

            // The same map, its entries the other way round.
            Byte[] otherOrder = [ bytes[0], .. CBORValue.Parse(bytes).AsMap().Reverse().SelectMany(entry => {
                                                   CBORValue value = entry.Value;
                                                   CBORValue key   = entry.Key;
                                                   return key.ToByteArray(CBORWriterOptions.Canonical).Concat(value.ToByteArray(CBORWriterOptions.Canonical));
                                               }) ];

            using (Assert.EnterMultipleScope())
            {

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToQRCode(), out _, out var error),  Is.True, error);

                foreach (var written in new[] { longer, otherOrder })
                {

                    // It says the same.
                    Assert.That(RoamingNetworkTrustAnchor.TryParse(CBORValue.Parse(written), out var same, out error),  Is.True, error);
                    Assert.That(same!.ToQRCode(),  Is.EqualTo(anchor.ToQRCode()));

                    Assert.That(RoamingNetworkTrustAnchor.TryParse(RoamingNetworkTrustAnchor.QRCodePrefix + written.ToBase45(), out _, out error),  Is.False);
                    Assert.That(error,  Does.StartWith("The QR code of a trust anchor is no deterministic CBOR: "));

                }

            }

        }

        #endregion

        #region A_further_URL_with_a_broken_escape_is_none()

        [Test]
        public void A_further_URL_with_a_broken_escape_is_none()
        {

            foreach (var further in new[] { "https%3A%2F%2Fmirror.example%2FRNs%2Frn1%", "https%3A%2F%2Fmirror.example%2FRNs%2Frn1%FF" })
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(RoamingNetworkTrustAnchor.TryParse($"https://hub.example/RNs/rn1?keys={new String('a', 64)}&alsoAt={further}", out _, out var error),  Is.False);
                    Assert.That(error,  Is.EqualTo($"A further URL of a trust anchor, '{further}', is no URL!"));
                }

        }

        #endregion

        #region A_trust_anchor_names_its_URLs_with_their_scheme(URL)

        /// <summary>
        /// A URL without a scheme is not taken for one of https, and white space around one is not left out.
        /// </summary>
        [TestCase("hub.example/RNs/rn1",            "A trust anchor names the absolute URLs of its roaming network!")]
        [TestCase("/RNs/rn1",                       "A trust anchor names the absolute URLs of its roaming network!")]
        [TestCase("https:/hub.example/RNs/rn1",     "A trust anchor names the absolute URLs of its roaming network!")]
        [TestCase("ftp://hub.example/RNs/rn1",      "The URL 'ftp://hub.example/RNs/rn1' of a trust anchor is no http or https URL!")]
        [TestCase(" https://hub.example/RNs/rn1",   "The URL ' https://hub.example/RNs/rn1' of a trust anchor must not contain white space, control characters or a backslash!")]
        [TestCase("https://hub.example/RNs/rn1\n",  "The URL 'https://hub.example/RNs/rn1\n' of a trust anchor must not contain white space, control characters or a backslash!")]
        public void A_trust_anchor_names_its_URLs_with_their_scheme(String URL, String Refusal)
        {

            var json = new JObject(new JProperty("@id",   "rn1"),
                                   new JProperty("urls",  new JArray(URL)),
                                   new JProperty("keys",  new JArray(new String('a', 64))));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingNetworkTrustAnchor.TryParse(json, out _, out var error),  Is.False);
                Assert.That(error,  Is.EqualTo(Refusal));
            }

        }

        #endregion

        #region A_trust_anchor_names_several_URLs()

        /// <summary>
        /// A trust anchor names its roaming network at several servers, the preferred one first, so that an app still
        /// finds the proofs when one is down or attacked: in its JSON and CBOR as "urls", in its URL each further URL
        /// escaped as an "alsoAt"; each URL once, and all of the same roaming network.
        /// </summary>
        [Test]
        public void A_trust_anchor_names_several_URLs()
        {

            var id       = new String('a', 64);
            var hub      = URL.Parse("https://hub.example/poi/RNs/rn1");
            var mirror   = URL.Parse("https://mirror.example/poi/RNs/rn1");
            var backup   = URL.Parse("http://backup.example:8080/RNs/rn1");
            var anchor   = new RoamingNetworkTrustAnchor(RoamingNetwork_Id.Parse("rn1"), [ hub, mirror, backup ], [ id ]);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(anchor.ToJSON()["urls"]!.Values<String>(),  Is.EqualTo(new[] { hub.ToString(), mirror.ToString(), backup.ToString() }));

                Assert.That(anchor.ToURL(),  Is.EqualTo($"https://hub.example/poi/RNs/rn1?keys={id}&alsoAt=https%3A%2F%2Fmirror.example%2Fpoi%2FRNs%2Frn1&alsoAt=http%3A%2F%2Fbackup.example%3A8080%2FRNs%2Frn1"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToURL(),    out var fromURL,    out var error),  Is.True, error);
                Assert.That(fromURL!.URLs,                                                                             Is.EqualTo(anchor.URLs));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToQRCode(), out var fromQRCode, out error),      Is.True, error);
                Assert.That(fromQRCode!.URLs,                                                                          Is.EqualTo(anchor.URLs));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToJSON(),   out var fromJSON,   out error),      Is.True, error);
                Assert.That(fromJSON!.URLs,                                                                            Is.EqualTo(anchor.URLs));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToCBOR(),   out var fromCBOR,   out error),      Is.True, error);
                Assert.That(fromCBOR!.URLs,                                                                            Is.EqualTo(anchor.URLs));

                // Refused: no URL, one twice, one of another roaming network, one with a query.
                Assert.That(() => new RoamingNetworkTrustAnchor(anchor.Id, [], [ id ]),
                            Throws.ArgumentException.With.Message.Contains("at least one URL"));

                Assert.That(() => new RoamingNetworkTrustAnchor(anchor.Id, [ hub, mirror, hub ], [ id ]),
                            Throws.ArgumentException.With.Message.Contains("each URL of its roaming network once"));

                Assert.That(() => new RoamingNetworkTrustAnchor(anchor.Id, [ hub, URL.Parse("https://mirror.example/poi/RNs/rn2") ], [ id ]),
                            Throws.ArgumentException.With.Message.Contains("name one roaming network, not 'rn1' and 'rn2'"));

                Assert.That(() => new RoamingNetworkTrustAnchor(anchor.Id, [ hub, URL.Parse("https://mirror.example/poi/RNs/rn1?x=1") ], [ id ]),
                            Throws.ArgumentException.With.Message.Contains("without a query"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse($"{hub}?keys={id}&alsoAt={Uri.EscapeDataString(hub.ToString())}",                     out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("once"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse($"{hub}?keys={id}&alsoAt=no%20URL",                                                    out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("is no URL"));

                var noURLs = anchor.ToJSON();
                noURLs["urls"] = new JArray();
                Assert.That(RoamingNetworkTrustAnchor.TryParse(noURLs, out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("at least one URL"));

                var oneURL = anchor.ToJSON();
                oneURL.Remove("urls");
                oneURL["url"] = hub.ToString();
                Assert.That(RoamingNetworkTrustAnchor.TryParse(oneURL, out _, out error),  Is.False, "the url of v1");

            }

        }

        #endregion

        #region A_trust_anchor_is_read_from_its_text_and_its_CBOR()

        [Test]
        public void A_trust_anchor_is_read_from_its_text_and_its_CBOR()
        {

            var id      = new String('a', 64);
            var anchor  = new RoamingNetworkTrustAnchor(RoamingNetwork_Id.Parse("rn1"), [ URL.Parse("https://hub.example/poi/RNs/rn1") ], [ id, new String('b', 64) ], 2,
                                                        ImmutableI18NString.Create(Languages.en, "Example"));

            // The CBOR of the anchor with one of its values replaced, or with one more key.
            CBORValue With(String Key, CBORValue Value)
            {
                var map = new CBORMap();
                foreach (var (key, value) in anchor.ToCBOR().AsMap())
                    if (!(key.TryGetText(out var text) && text == Key))
                        map.Add(key, value);
                map.Add(CBORValue.FromText(Key), Value);
                return map;
            }

            using (Assert.EnterMultipleScope())
            {

                // A scanned text is the QR code, or else the URL.
                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToQRCode() + "\n", out var fromQRCode, out var error),  Is.True, error);
                Assert.That(JToken.DeepEquals(fromQRCode!.ToJSON(), anchor.ToJSON()),                                         Is.True);

                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToURL(), out var fromURL, out error),                    Is.True, error);
                Assert.That(fromURL!.URLs,                                                                                     Is.EqualTo(anchor.URLs));
                Assert.That(fromURL.Keys,                                                                                      Is.EqualTo(anchor.Keys));
                Assert.That(fromURL.MinConsensus,                                                                              Is.EqualTo((Byte) 2));

                Assert.That(RoamingNetworkTrustAnchor.TryParse("no trust anchor", out _, out error),                          Is.False);
                Assert.That(error,                                                                                             Does.Contain(RoamingNetworkTrustAnchor.QRCodePrefix));

                // The QR code of another version is said to be one, and a text neither a QR code nor an http(s) URL is
                // not read as a URL: the keys it lacks are not what is wrong with it.
                Assert.That(RoamingNetworkTrustAnchor.TryParse("WWCP/TA-1:" + anchor.ToQRCode()[RoamingNetworkTrustAnchor.QRCodePrefix.Length..], out _, out error),  Is.False);
                Assert.That(error,  Is.EqualTo("A trust anchor of another version, 'WWCP/TA-1:', is not read: its QR code starts with 'WWCP/TA-2:'!"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse("urn:wwcp:rn1", out _, out error),                             Is.False);
                Assert.That(error,  Is.EqualTo("A trust anchor is the text of its QR code, 'WWCP/TA-2:' and the Base45 of its CBOR, or its URL!"));

                // Its CBOR, read as it is written.
                Assert.That(RoamingNetworkTrustAnchor.TryParse(anchor.ToCBOR(), out var fromCBOR, out error),                  Is.True, error);
                Assert.That(JToken.DeepEquals(fromCBOR!.ToJSON(), anchor.ToJSON()),                                           Is.True);

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("@context",     CBORValue.FromText("https://example.org")), out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("JSON-LD context"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("@id",          CBORValue.FromText("rn9")),                 out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("names the URL of 'rn1'"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("keys",         CBORValue.FromArray(CBORValue.FromText(id))), out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("32 bytes each"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("minConsensus", CBORValue.FromUInt64(0)),                   out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("from 1 to"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("minConsensus", CBORValue.FromUInt64(3)),                   out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("needs identity keys of as many holders"));

                Assert.That(RoamingNetworkTrustAnchor.TryParse(With("name",         CBORValue.FromText("Example")),             out _, out error),  Is.False);

                Assert.That(RoamingNetworkTrustAnchor.TryParse(CBORValue.FromArray(),                                           out _, out error),  Is.False);
                Assert.That(error,  Does.Contain("must be a map"));

            }

        }

        #endregion

        #region An_app_scans_the_trust_anchor_and_verifies_a_proof_over_HTTP()

        [Test]
        public async Task An_app_scans_the_trust_anchor_and_verifies_a_proof_over_HTTP()
        {

            var now      = Timestamp.Now;
            var history  = Attested(now.AddHours(-1), now.AddDays(30), now);

            await using var httpServer = new HTTPServer(IPAddress: IPv4Address.Localhost, TCPPort: IPPort.Zero, AutoStart: true);
            await using var poiAPI     = new POI_API(httpServer);

            poiAPI.AddRoamingNetworkHistory(history);

            using var httpClient    = new HttpClient();

            // The operator prints the URI of its trust anchor as a QR code; the app scans it.
            var trustAnchorJSON     = JObject.Parse(await httpClient.GetStringAsync($"http://127.0.0.1:{httpServer.TCPPort}/RNs/rn1/trustAnchor"));
            var keyStatementJSON    = JObject.Parse(await httpClient.GetStringAsync($"http://127.0.0.1:{httpServer.TCPPort}/RNs/rn1/keyStatement"));

            // Asked for in another case, it is the same one.
            Assert.That(await httpClient.GetStringAsync($"http://127.0.0.1:{httpServer.TCPPort}/RNs/RN1/trustAnchor"),
                        Is.EqualTo(await httpClient.GetStringAsync($"http://127.0.0.1:{httpServer.TCPPort}/RNs/rn1/trustAnchor")));

            Assert.That(RoamingNetworkTrustAnchor.TryParse(URL.Parse(trustAnchorJSON["uri"]!.Value<String>()!), out var anchor, out var error), Is.True, error);

            // Where the app finds the proofs: below the roaming network the anchor names.
            var proofText           = await httpClient.GetStringAsync($"{anchor!.URLs[0]}/CSs/{S1}/proof");

            Assert.That(RoamingNetworkProof.TryParse(proofText, out var proof, out error), Is.True, error);

            var (_, identity)       = Keys(history.Head.RoamingNetwork);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(anchor.URLs.Select(url => url.ToString()),                   Is.EqualTo(new[] { $"http://127.0.0.1:{httpServer.TCPPort}/RNs/rn1" }));
                Assert.That(anchor.Keys,                                                 Is.EqualTo(new[] { identity.Public.Id }));
                Assert.That(keyStatementJSON["signatures"]![0]!["keyId"]!.Value<String>(),  Is.EqualTo(identity.Public.Id));
                Assert.That(proof!.Verify(anchor.Keys, out _, out error),                Is.True, error);
            }

        }

        #endregion

    }

}

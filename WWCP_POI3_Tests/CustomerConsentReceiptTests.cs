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

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// Privacy-preserving bilateral pre-session customer consent receipts (SPECIFICATION.md, section 14.9).
    /// </summary>
    [TestFixture]
    public class CustomerConsentReceiptTests
    {

        private static Ed25519PrivateKeyParameters NewEd25519Key()
        {
            var gen = new Ed25519KeyPairGenerator();
            gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            return (Ed25519PrivateKeyParameters) gen.GenerateKeyPair().Private;
        }

        [Test]
        public void Verifies_bilateral_and_driver_pinned_consent_receipts_and_rejects_party_key_reuse()
        {

            var created     = DateTimeOffset.Parse("2026-06-01T08:00:00.000Z");
            var consentedAt = DateTimeOffset.Parse("2026-06-01T09:59:40.000Z");
            var counterAt   = DateTimeOffset.Parse("2026-06-01T09:59:41.000Z");
            var startedAt   = DateTimeOffset.Parse("2026-06-01T10:00:00.000Z");
            var evaluatedAt = DateTimeOffset.Parse("2026-06-01T10:30:00.000Z");

            var rnId        = RoamingNetwork_Id.Parse("rn1");
            var rnoId       = RoamingNetworkOperator_Id.Parse("GraphDefined");
            var cpoId       = ChargingStationOperator_Id.Parse("DE*GEF");
            var empId       = EMobilityProvider_Id.Parse("DE-GDF");
            var tariffId    = ChargingTariff_Id.Parse("DE*GEF*T_DC");
            var evseId      = EVSE_Id.Parse("DE*GEF*E1*1");
            var driverEph   = NewEd25519Key();

            var tariff = new ChargingTariff(
                tariffId,
                Currency:   Currency.EUR,
                Elements:   [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.35m, null, 1m) ]) ],
                Created:    created,
                LastChange: created);

            var offer = new ChargingTariffOffer(
                ChargingTariffOffer_Id.Parse("gdf-roaming-flat"),
                Name:                        I18NString.Create("GDF Roaming"),
                ChargingTariff:              new ChargingTariffOfferPrice(Currency.EUR, [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.39m, 19m, 1m) ]) ]),
                ChargingStationOperatorIds:  [ cpoId ],
                Created:                     created,
                LastChange:                  created);

            var empSignPriv = NewEd25519Key();
            var empIdPriv   = NewEd25519Key();
            var empSignPub  = POIPublicKey.From(empSignPriv);
            var empIdPub    = POIPublicKey.From(empIdPriv);

            var baseNet = new RoamingNetwork(
                rnId,
                Created:                   created,
                Operator:                  new RoamingNetworkOperator(rnoId, Created: created),
                ChargingStationOperators:  [
                    new ChargingStationOperator(
                        cpoId,
                        Created:         created,
                        ChargingTariffs: [ tariff ],
                        ChargingPools:   [
                            new ChargingPool(
                                ChargingPool_Id.Parse("DE*GEF*P1"),
                                Created: created,
                                ChargingStations: [
                                    new ChargingStation(
                                        ChargingStation_Id.Parse("DE*GEF*S1"),
                                        Created: created,
                                        EVSEs:   [ new EVSE(evseId, ChargingTariffIds: [ tariffId ], Created: created) ])
                                ])
                        ])
                ],
                EMobilityProviders: [
                    new EMobilityProvider(empId, Created: created, ChargingTariffOffers: [ offer ])
                ]).WithKeys();

            var history     = RoamingNetworkHistory.Start(baseNet);
            var network     = history.Head.RoamingNetwork;
            var rnoSigning  = TestParties.Key(TestParties.Party(network), POIKeyKind.Signing);
            var rnoIdentity = TestParties.Key(TestParties.Party(network), POIKeyKind.Identity);
            var cpoSigning  = TestParties.Key(TestParties.Party(cpoId),   POIKeyKind.Signing);
            var empSigning  = TestParties.Key(new POIPartyId(nameof(EMobilityProvider), empId.ToString()), POIKeyKind.Signing);

            var statement   = RoamingNetworkKeyStatement.Create(rnoIdentity.Private, COSEAlgorithm.ES512, 1, network.Id, network.Operator!.Id, [ rnoIdentity.Public ], created, created.AddDays(30));
            var certificate = RoamingNetworkSigningKeyCertificate.Create(rnoIdentity.Private, COSEAlgorithm.ES512, network.Operator!.Id, rnoSigning.Public, created);

            Assert.That(history.Commit(network.CreateSignedChangeSet(
                [ RoamingNetworkChange.UpdateProperty(network.Operator!, RoamingNetworkKeyStatement.JSONProperty,          null, statement.ToJSON()),
                  RoamingNetworkChange.UpdateProperty(network.Operator!, RoamingNetworkSigningKeyCertificate.JSONProperty, null, new JArray(certificate.ToJSON(Embedded: true))) ],
                CreatedAt: created)).IsCommitted, Is.True);

            history.AttestationSigners = [ new RoamingNetworkCommitSigner(rnoSigning.Private, rnoSigning.Public.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];
            Assert.That(history.TryAttest(out _, out var attestError, startedAt), Is.True, attestError);

            Assert.That(history.TryGetChargingStationProof(evseId, out var proof, out var proofError, At: startedAt), Is.True, proofError);

            var anchor = new RoamingNetworkTrustAnchor(network.Id, [ URL.Parse("https://poi.example/poi/RNs/rn1") ], [ rnoIdentity.Public.Id ]);
            var eval   = RoamingNetworkTrustContext.Evaluate(anchor, history.Head.RoamingNetwork.Operator!.KeyStatement!, [ rnoIdentity.Public.Id ], At: startedAt);
            Assert.That(eval.Context, Is.Not.Null, eval.VerificationError);

            Assert.That(VerifiedChargingStation.TryVerify(eval.Context!, proof!, out var station, out var stationError, EVSEId: evseId.ToString()),
                        Is.True, stationError);

            var tariffJSON = station!.Tariffs[evseId.ToString()][0];
            var nonce      = "0123456789abcdef0123456789abcdef";

            var consent = CustomerConsent.Create(
                driverEph, COSEAlgorithm.Ed25519, rnId, evseId.ToString(), nonce,
                consentedAt, consentedAt.AddMinutes(5),
                ChargingMode: SessionPriceAgreement.AdHoc,
                Tariff:       tariffJSON);

            var receipt = CustomerConsentReceipt.Create(
                cpoSigning.Private, cpoSigning.Public.Id, COSEAlgorithm.ES256,
                consent, CustomerConsentReceipt.ChargingStationOperatorRole, cpoId.ToString(),
                counterAt);

            // 1. Neutral verifier without local CustomerConsentPolicy -> bilateral-receipt-verified.
            Assert.That(CustomerConsentVerification.TryVerify(receipt.JSON, station, evseId.ToString(), startedAt, evaluatedAt,
                                                              out var bilateral, out var verifyError,
                                                              ChargingMode: SessionPriceAgreement.AdHoc,
                                                              Tariff:       tariffJSON),
                        Is.True, verifyError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(bilateral!.Status,          Is.EqualTo("bilateral-receipt-verified"));
                Assert.That(bilateral.DriverOrigin,     Is.EqualTo("unpinned"));
                Assert.That(bilateral.CustomerIdentity, Is.EqualTo("ephemeral-unlinked"));
                Assert.That(bilateral.Role,             Is.EqualTo("chargingStationOperator"));
            }

            // 2. Driver's own app pinning expectedEphemeralKeyThumbprint -> driver-pinned-receipt-verified.
            var pin = new CustomerConsentPolicy(ExpectedEphemeralKeyThumbprint: consent.EphemeralKey.Id);
            Assert.That(CustomerConsentVerification.TryVerify(receipt.JSON, station, evseId.ToString(), startedAt, evaluatedAt,
                                                              out var pinned, out verifyError,
                                                              ChargingMode: SessionPriceAgreement.AdHoc,
                                                              Tariff:       tariffJSON,
                                                              Policy:       pin),
                        Is.True, verifyError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(pinned!.Status,       Is.EqualTo("driver-pinned-receipt-verified"));
                Assert.That(pinned.DriverOrigin,  Is.EqualTo("caller-pinned"));
                Assert.That(pinned.ReceiptDigest, Is.EqualTo(receipt.Digest()));
            }

            // 3. CPO reusing its own signing key as ephemeralKey -> invalid.
            var selfDealtConsent = CustomerConsent.Create(
                cpoSigning.Private, COSEAlgorithm.ES256, rnId, evseId.ToString(), nonce,
                consentedAt, consentedAt.AddMinutes(5),
                Tariff: tariffJSON);
            var selfDealtReceipt = CustomerConsentReceipt.Create(
                cpoSigning.Private, cpoSigning.Public.Id, COSEAlgorithm.ES256,
                selfDealtConsent, CustomerConsentReceipt.ChargingStationOperatorRole, cpoId.ToString(),
                counterAt);

            Assert.That(CustomerConsentVerification.TryVerify(selfDealtReceipt.JSON, station, evseId.ToString(), startedAt, evaluatedAt,
                                                              out var selfDealt, out verifyError,
                                                              Tariff: tariffJSON),
                        Is.True, verifyError);
            Assert.That(selfDealt!.Status, Is.EqualTo("invalid"));
            Assert.That(selfDealt.Detail,  Does.Contain("An RNO, CPO or EMSP key cannot serve as an ephemeral customer consent key"));

            // 4. EMSP-countersigned contract roaming offer receipt -> bilateral-receipt-verified.
            Assert.That(history.TryGetOfferProof(evseId, out var offerProof, out var offerErr, empId, At: startedAt), Is.True, offerErr);
            Assert.That(VerifiedChargingTariffOffers.TryVerify(eval.Context!, offerProof!, evseId.ToString(), out var verifiedOffers, out var vOfferErr, empId.ToString()),
                        Is.True, vOfferErr);

            var offerJSON  = verifiedOffers!.ProviderApplicableOffer!;
            var empConsent = CustomerConsent.Create(
                driverEph, COSEAlgorithm.Ed25519, rnId, evseId.ToString(), nonce,
                consentedAt, consentedAt.AddMinutes(5),
                ChargingMode:        SessionPriceAgreement.Contract,
                Offer:               offerJSON,
                EMobilityProviderId: empId.ToString());
            var empReceipt = CustomerConsentReceipt.Create(
                empSigning.Private, empSigning.Public.Id, COSEAlgorithm.ES256,
                empConsent, CustomerConsentReceipt.EMobilityProviderRole, empId.ToString(),
                counterAt);

            Assert.That(CustomerConsentVerification.TryVerify(empReceipt.JSON, station, evseId.ToString(), startedAt, evaluatedAt,
                                                              out var empVerified, out verifyError,
                                                              ChargingMode: SessionPriceAgreement.Contract,
                                                              Offer:        offerJSON,
                                                              Provider:     verifiedOffers.Provider),
                        Is.True, verifyError);
            Assert.That(empVerified!.Status, Is.EqualTo("bilateral-receipt-verified"));
            Assert.That(empVerified.Role,    Is.EqualTo("eMobilityProvider"));

            // 5. The keys of a provider given as JSON are those a provider of the content may have (4.1).
            String? VerifyWith(Action<JObject> Change)
            {

                var provider = (JObject) verifiedOffers.Provider!.DeepClone();
                Change(provider);

                // Refused whether there is a receipt or not.
                var refused  = !CustomerConsentVerification.TryVerify(null, station, evseId.ToString(), startedAt, evaluatedAt,
                                                                      out _, out var withoutReceipt,
                                                                      Provider: provider);

                if (!CustomerConsentVerification.TryVerify(empReceipt.JSON, station, evseId.ToString(), startedAt, evaluatedAt,
                                                           out var verification, out var refusal,
                                                           ChargingMode: SessionPriceAgreement.Contract,
                                                           Offer:        offerJSON,
                                                           Provider:     provider))
                {
                    Assert.That(verification,   Is.Null);
                    Assert.That(withoutReceipt, Is.EqualTo(refusal));
                    return refusal;
                }

                Assert.That(refused,             Is.False, withoutReceipt);
                Assert.That(verification.Status, Is.EqualTo("bilateral-receipt-verified"), verification.Detail);
                return null;

            }

            static JArray Keys(JObject Provider, String Name) => (JArray) Provider[Name]!;

            const String signingKeys   = "signingKeys";
            const String identityKeys  = "identityKeys";
            const String usages        = "usages";

            var signingKeyId   = verifiedOffers.Provider![signingKeys]! [0]!["@id"]!.Value<String>();
            var identityKeyId  = verifiedOffers.Provider![identityKeys]![0]!["@id"]!.Value<String>();

            using (Assert.EnterMultipleScope())
            {

                // Refused
                Assert.That(VerifyWith(provider => Keys(provider, signingKeys). Add(Keys(provider, signingKeys) [0].DeepClone())),
                            Is.EqualTo($"A signing key of the e-mobility provider '{empId}' must not be given twice!"));

                Assert.That(VerifyWith(provider => Keys(provider, identityKeys).Add(Keys(provider, identityKeys)[0].DeepClone())),
                            Is.EqualTo($"An identity key of the e-mobility provider '{empId}' must not be given twice!"));

                Assert.That(VerifyWith(provider => Keys(provider, identityKeys).Add(Keys(provider, signingKeys) [0].DeepClone())),
                            Is.EqualTo($"The key '{signingKeyId}' of the e-mobility provider '{empId}' must not be both a signing and an identity key!"));

                Assert.That(VerifyWith(provider => Keys(provider, identityKeys)[0][usages] = new JArray(POIKeyUsages.PriceStatements)),
                            Is.EqualTo($"The identity key '{identityKeyId}' of the e-mobility provider '{empId}' names no usages: they are of signing keys!"));

                Assert.That(VerifyWith(provider => Keys(provider, signingKeys) [0][usages] = new JArray(POIKeyUsages.CalibrationCertificates)),
                            Is.EqualTo($"The signing key '{signingKeyId}' of the e-mobility provider '{empId}' may not name the usage 'calibrationCertificates'!"));

                Assert.That(VerifyWith(provider => provider[identityKeys] = JValue.CreateNull()),
                            Does.EndWith("must be a JSON array!"));

                // Taken
                Assert.That(VerifyWith(provider => provider.Remove(identityKeys)),
                            Is.Null);

                Assert.That(VerifyWith(provider => Keys(provider, signingKeys) [0][usages] = new JArray(POIKeyUsages.PriceStatements)),
                            Is.Null);

                Assert.That(VerifyWith(provider => { Keys(provider, signingKeys). Insert(0, empSignPub.ToJSON(Embedded: true));
                                                     Keys(provider, identityKeys).Insert(0, empIdPub.  ToJSON(Embedded: true)); }),
                            Is.Null);

            }

        }

    }

}

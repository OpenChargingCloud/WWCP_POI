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
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// Calibration laboratories: parties of their own, with their accreditations, which the roaming network operator
    /// changes, and signing keys which may sign their calibration certificates (SPECIFICATION.md 4.1).
    /// </summary>
    [TestFixture]
    public class CalibrationLaboratoryTests
    {

        #region Data

        private static readonly DateTimeOffset            Created  = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        private static readonly DateTimeOffset            T0       = DateTimeOffset.Parse("2026-10-26T09:00:00Z");

        private static readonly CalibrationLaboratory_Id  LAB      = CalibrationLaboratory_Id.Parse("EM-LAB");
        private static readonly CalibrationLaboratory_Id  LAB2     = CalibrationLaboratory_Id.Parse("PTB-LAB");

        #endregion

        #region DAkkS(Number = "D-K-15071-01-00", ItemTypes = both)

        private static Accreditation DAkkS(String     Number      = "D-K-15071-01-00",
                                           String[]?  ItemTypes   = null)

            => new ("DAkkS",
                    Number,
                    ItemTypes ?? [ QIDigitalItem.ChargingStationType, QIDigitalItem.EnergyMeterType ],
                    DateTimeOffset.Parse("2026-01-01T00:00:00.000Z"),
                    DateTimeOffset.Parse("2031-01-01T00:00:00.000Z"),
                    Scope:     ImmutableI18NString.Create(Languages.en, "Electrical energy meters, charging stations"),
                    ScopeURL:  URL.Parse("https://www.dakks.de/as/ast/d/D-K-15071-01-00.pdf"));

        #endregion

        #region NewNetwork(Laboratories)

        private static RoamingNetwork NewNetwork(params CalibrationLaboratory[] Laboratories)

            => new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"),
                                  Created:                  Created,
                                  CalibrationLaboratories:  Laboratories.Length > 0
                                                                ? Laboratories
                                                                : [ new CalibrationLaboratory(LAB,
                                                                                              I18NString.Create(Languages.en, "EM test laboratory"),
                                                                                              Accreditations:  [ DAkkS() ],
                                                                                              Created:         Created) ]).WithKeys();

        #endregion

        #region Change(Network, Changes) / Apply(Network, ChangeSet)

        private static RoamingNetworkChangeSet Change(RoamingNetwork                Network,
                                                      params RoamingNetworkChange[] Changes)

            => Network.CreateChangeSet(Changes, CreatedAt: T0);

        private static (Boolean Applied, String? Error, RoamingNetwork? Network) Apply(RoamingNetwork           Network,
                                                                                       RoamingNetworkChangeSet  ChangeSet)

            => (Network.TryApplyChangeSet(ChangeSet, out var applied, out var error), error, applied);

        #endregion


        #region A_laboratory_reads_back_what_it_writes()

        [Test]
        public void A_laboratory_reads_back_what_it_writes()
        {

            var network  = NewNetwork();
            var json     = network.ToJSON();
            var text     = json.ToString();

            Assert.That(RoamingNetwork.TryParse(json,             out var fromJSON, out var jsonError), Is.True, jsonError);
            Assert.That(RoamingNetwork.TryParse(network.ToCBOR(), out var fromCBOR, out var cborError), Is.True, cborError);

            var laboratory = network.CalibrationLaboratories.Single();

            using (Assert.EnterMultipleScope())
            {

                Assert.That(JToken.DeepEquals(fromJSON!.ToJSON(), json),                                          Is.True);
                Assert.That(JToken.DeepEquals(fromCBOR!.ToJSON(), json),                                          Is.True);

                Assert.That(laboratory.Accreditations.Single().Standard,                                          Is.EqualTo("ISO/IEC 17025:2017"));
                Assert.That(laboratory.ToJSON().ToString(),                                                       Does.Contain("\"@context\": \"https://open.charging.cloud/contexts/wwcp/roamingNetwork/calibrationLaboratory/v1\""));
                Assert.That(text,                                                                                 Does.Not.Contain("roamingNetwork/calibrationLaboratory/v1"));
                Assert.That(text,                                                                                 Does.Contain("\"validFrom\": \"2026-01-01T00:00:00.000Z\""));
                Assert.That(text,                                                                                 Does.Contain("\"itemTypes\": [\r\n").Or.Contain("\"itemTypes\": [\n"));

                // Its identification is compared without case, as OrdinalIgnoreCase compares: no character outside ASCII
                // becomes an ASCII one.
                Assert.That(network.TryGetCalibrationLaboratoryById(CalibrationLaboratory_Id.Parse("em-lab"), out var folded), Is.True);
                Assert.That(folded!.Id.ToString(),                                                                Is.EqualTo("EM-LAB"));
                Assert.That(CalibrationLaboratory_Id.Parse("ÄM-LAB"),                                             Is.EqualTo(CalibrationLaboratory_Id.Parse("äM-LAB")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-ᾳ"),                                              Is.EqualTo(CalibrationLaboratory_Id.Parse("LAB-ᾼ")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-µ"),                                              Is.EqualTo(CalibrationLaboratory_Id.Parse("LAB-Μ")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-\U00010400"),                                    Is.EqualTo(CalibrationLaboratory_Id.Parse("LAB-\U00010428")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-ß"),                                              Is.Not.EqualTo(CalibrationLaboratory_Id.Parse("LAB-ẞ")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-ı"),                                              Is.Not.EqualTo(CalibrationLaboratory_Id.Parse("LAB-I")));
                Assert.That(CalibrationLaboratory_Id.Parse("LAB-ſ"),                                              Is.Not.EqualTo(CalibrationLaboratory_Id.Parse("LAB-S")));

                // Its accreditation, on a whole day and at a time.
                Assert.That(laboratory.TryGetAccreditationOnDay(QIDigitalItem.EnergyMeterType, new DateOnly(2030, 12, 31), out _),                     Is.True);
                Assert.That(laboratory.TryGetAccreditationOnDay(QIDigitalItem.EnergyMeterType, new DateOnly(2031, 1, 1),   out _),                     Is.False);
                Assert.That(laboratory.TryGetAccreditationOnDay(QIDigitalItem.EnergyMeterType, new DateOnly(2030, 12, 31), out _, "d-k-15071-01-00"),  Is.True);
                Assert.That(laboratory.TryGetAccreditation     (QIDigitalItem.EnergyMeterType, T0,                         out _, "D-K-99999-01-00"),  Is.False);

            }

        }

        #endregion

        #region Accreditations_are_read_as_section_4_1_says()

        [Test]
        public void Accreditations_are_read_as_section_4_1_says()
        {

            String? Refusal(Action<JObject> Change)
            {
                var json = DAkkS().ToJSON();
                Change(json);
                return Accreditation.TryParse(json, out _, out var error) ? null : error;
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal(json => { }),                                                         Is.Null);
                Assert.That(Refusal(json => json["level"] = "gold"),                                      Is.EqualTo("An accreditation has no property 'level'!"));
                Assert.That(Refusal(json => json.Remove("number")),                                       Is.EqualTo("An accreditation needs its accreditation body, its number, its standard, the types of items it covers, and when it begins and stops holding!"));
                Assert.That(Refusal(json => json["itemTypes"] = new JArray("EnergyMeter", "ChargingStation")),
                                                                                                          Is.EqualTo("The types of items of the accreditation 'D-K-15071-01-00' of 'DAkkS' are written in their ordinal order!"));
                Assert.That(Refusal(json => json["itemTypes"] = new JArray("GridConnectionPoint")),       Does.Contain("The type of item 'GridConnectionPoint' of the accreditation 'D-K-15071-01-00' of 'DAkkS' is unknown"));
                Assert.That(Refusal(json => json["standard"] = "ISO/IEC 17025:2005"),                     Does.Contain("The standard 'ISO/IEC 17025:2005' of the accreditation 'D-K-15071-01-00' of 'DAkkS' is unknown"));
                Assert.That(Refusal(json => json["validFrom"] = "2026-01-01T00:00:00Z"),                  Is.EqualTo("The validFrom of an accreditation must be written as yyyy-MM-ddTHH:mm:ss.fffZ, not '2026-01-01T00:00:00Z'!"));
                Assert.That(Refusal(json => json["validUntil"] = "2025-01-01T00:00:00.000Z"),             Does.Contain("must begin to hold before it stops holding!"));
                Assert.That(Refusal(json => json["number"] = " D-K-1"),                                   Does.Contain("must be a nonempty text without leading or trailing white space!"));

            }

        }

        #endregion

        #region An_accreditation_is_held_once_in_a_network()

        [Test]
        public void An_accreditation_is_held_once_in_a_network()
        {

            using (Assert.EnterMultipleScope())
            {

                Assert.That(() => new CalibrationLaboratory(LAB, Accreditations: [ DAkkS(), DAkkS("d-k-15071-01-00") ], Created: Created),
                            Throws.ArgumentException.With.Message.Contains("The accreditation 'd-k-15071-01-00' of 'DAkkS' of the calibration laboratory 'EM-LAB' must not be given twice!"));

                Assert.That(() => NewNetwork(new CalibrationLaboratory(LAB,  Accreditations: [ DAkkS() ], Created: Created),
                                             new CalibrationLaboratory(LAB2, Accreditations: [ DAkkS("D-K-15071-01-00") ], Created: Created)),
                            Throws.Exception.With.Message.Contains("The accreditation 'D-K-15071-01-00' of 'DAkkS' of the calibration laboratory 'PTB-LAB' is one of the calibration laboratory 'EM-LAB' already!"));

            }

        }

        #endregion

        #region The_keys_of_a_laboratory_sign_its_certificates()

        [Test]
        public void The_keys_of_a_laboratory_sign_its_certificates()
        {

            var (_, labKey) = TestParties.Key(TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(() => new CalibrationLaboratory(LAB, SigningKeys: [ new POIPublicKey(labKey.Key, Usages: [ POIKeyUsages.Party, POIKeyUsages.CalibrationCertificates ]) ], Created: Created),
                            Throws.Nothing);

                Assert.That(() => new CalibrationLaboratory(LAB, SigningKeys: [ new POIPublicKey(labKey.Key, Usages: [ POIKeyUsages.Infrastructure ]) ], Created: Created),
                            Throws.ArgumentException.With.Message.Contains($"The signing key '{labKey.Id}' of the calibration laboratory 'EM-LAB' may not name the usage 'infrastructure'!"));

                Assert.That(() => new ConformityAssessmentBody(ConformityAssessmentBody_Id.Parse("PTB"), SigningKeys: [ new POIPublicKey(labKey.Key, Usages: [ POIKeyUsages.CalibrationCertificates ]) ], Created: Created),
                            Throws.ArgumentException.With.Message.Contains("may not name the usage 'calibrationCertificates'!"));

            }

        }

        #endregion

        #region The_RNO_changes_the_accreditations_and_the_laboratory_the_rest()

        [Test]
        public void The_RNO_changes_the_accreditations_and_the_laboratory_the_rest()
        {

            var rn1         = NewNetwork();
            var laboratory  = rn1.CalibrationLaboratories.Single();
            var renewed     = new JArray(DAkkS("D-K-15071-02-00").ToJSON());
            var current     = new JArray(laboratory.Accreditations.Select(accreditation => accreditation.ToJSON()));

            var phoneByLab  = Change(rn1, RoamingNetworkChange.UpdateProperty(laboratory, "telephone",      null,    "+49 3641 1234")).SignedBy(TestParties.Party(LAB));
            var accrByLab   = Change(rn1, RoamingNetworkChange.UpdateProperty(laboratory, "accreditations", current, renewed)).        SignedBy(TestParties.Party(LAB));
            var accrByRNO   = Change(rn1, RoamingNetworkChange.UpdateProperty(laboratory, "accreditations", current, renewed)).        SignedBy(TestParties.Party(rn1));

            var newLab      = new CalibrationLaboratory(LAB2, Accreditations: [ DAkkS("D-K-15071-01-00") ], Created: T0);
            var otherByRNO  = Change(rn1, RoamingNetworkChange.Add(new CalibrationLaboratory(LAB2,
                                                                             IdentityKeys:  [ TestParties.Key(TestParties.Party(LAB2), POIKeyKind.Identity).Public ],
                                                                             SigningKeys:   [ TestParties.Key(TestParties.Party(LAB2)).Public ],
                                                                             Created:       T0))).
                                  SignedBy(TestParties.Party(rn1)).
                                  SignedBy(TestParties.Party(LAB2), POIKeyKind.Identity);
            var removed     = Change(rn1, RoamingNetworkChange.Remove(LAB)).SignedBy(TestParties.Party(rn1));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Apply(rn1, phoneByLab).Applied,             Is.True, Apply(rn1, phoneByLab).Error);
                Assert.That(Apply(rn1, accrByLab). Error,               Does.Contain("needs a signature by a signing key of the roaming network operator"));

                var (applied, error, renewedNetwork) = Apply(rn1, accrByRNO);
                Assert.That(applied,                                    Is.True, error);
                Assert.That(renewedNetwork!.CalibrationLaboratories.Single().Accreditations.Single().Number,  Is.EqualTo("D-K-15071-02-00"));

                Assert.That(() => Change(rn1, RoamingNetworkChange.Add(newLab)),  Throws.ArgumentException.With.Message.Contains("The accreditation 'D-K-15071-01-00' of 'DAkkS' of the calibration laboratory 'PTB-LAB' is one of the calibration laboratory 'EM-LAB' already!"));
                Assert.That(Apply(rn1, otherByRNO).Applied,             Is.True, Apply(rn1, otherByRNO).Error);
                Assert.That(Apply(rn1, removed).   Applied,             Is.True, Apply(rn1, removed).Error);

            }

        }

        #endregion

    }

}

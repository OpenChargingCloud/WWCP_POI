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

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// The QI-Digital documents: digital calibration certificates of single charging stations and energy meters, digital
    /// declarations and certificates of conformity of their models, signed by their issuers with their signing keys and
    /// checked against the roaming network.
    /// </summary>
    [TestFixture]
    public partial class QIDigitalTests
    {

        #region Data

        private static readonly DateTimeOffset                  Created    = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        private static readonly DateTimeOffset                  T0         = DateTimeOffset.Parse("2026-10-26T09:00:00Z");

        private static readonly ChargingStationOperator_Id      GEF        = ChargingStationOperator_Id.    Parse("DE*GEF");
        private static readonly ChargingStation_Id              S1         = ChargingStation_Id.            Parse("DE*GEF*S1");
        private static readonly EnergyMeter_Id                  Meter1     = EnergyMeter_Id.                Parse("meter-1");
        private static readonly ChargingStationManufacturer_Id  ACME       = ChargingStationManufacturer_Id.Parse("ACME");
        private static readonly EnergyMeterManufacturer_Id      METERS     = EnergyMeterManufacturer_Id.    Parse("METERS");
        private static readonly EnergyMeterManufacturer_Id      OTHERS     = EnergyMeterManufacturer_Id.    Parse("OTHERS");
        private static readonly ChargingStationModel_Id         DC300      = ChargingStationModel_Id.       Parse("DC-300");
        private static readonly EnergyMeterModel_Id             M500       = EnergyMeterModel_Id.           Parse("M-500");
        private static readonly ConformityAssessmentBody_Id     PTB        = ConformityAssessmentBody_Id.   Parse("PTB");
        private static readonly CalibrationLaboratory_Id        LAB        = CalibrationLaboratory_Id.      Parse("EM-LAB");

        private static readonly HardwareRevision                R30        = HardwareRevision.Parse("3.0");
        private static readonly FirmwareVersion                 F17        = FirmwareVersion. Parse("1.7");
        private static readonly FirmwareVersion                 F18        = FirmwareVersion. Parse("1.8");

        private static readonly DigitalCertificateOfConformity_Id  TypeExamination  = DigitalCertificateOfConformity_Id.Parse("DE-26-M-PTB-0042");
        private static readonly DigitalCertificateOfConformity_Id  QualitySystem    = DigitalCertificateOfConformity_Id.Parse("DE-26-QS-PTB-0007");
        private static readonly EnergyMeterTemplate_Id             MeterTemplate    = EnergyMeterTemplate_Id.Parse("DE*GEF*EMT_M500");

        #endregion

        #region NewNetwork(MeterOfTemplate = false, StationSerialNumber = "DC300-0001")

        /// <summary>
        /// The network of the tests; its energy meter names its manufacturer, model, hardware revision and firmware version
        /// itself, or takes them from an energy meter template of its operator; its charging station has the given serial
        /// number, or none.
        /// </summary>
        private static RoamingNetwork NewNetwork(Boolean  MeterOfTemplate      = false,
                                                 String?  StationSerialNumber  = "DC300-0001")

            => new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"),
                    Created:                       Created,
                    ChargingStationManufacturers:  [ new ChargingStationManufacturer(ACME,
                                                                                     Models:   [ new ChargingStationModel(DC300,
                                                                                                                          HardwareRevisions: [ HardwareRevision.Parse("1.1") ],
                                                                                                                          FirmwareVersions:  [ FirmwareVersion. Parse("4.3") ]) ],
                                                                                     Created:  Created) ],
                    EnergyMeterManufacturers:      [ new EnergyMeterManufacturer(METERS,
                                                                                 Models:   [ new EnergyMeterModel(M500,
                                                                                                                  HardwareRevisions: [ R30 ],
                                                                                                                  FirmwareVersions:  [ F17, F18 ],
                                                                                                                  AccuracyClass:     "B") ],
                                                                                 Created:  Created),
                                                     new EnergyMeterManufacturer(OTHERS, Created: Created) ],
                    ConformityAssessmentBodies:    [ new ConformityAssessmentBody(PTB,
                                                                                  I18NString.Create(Languages.en, "PTB"),
                                                                                  NotifiedBodyNumber:  "0102",
                                                                                  NotifiedFor:         [ ConformityAssessmentBody.Legislations.MID ],
                                                                                  Created:             Created),
                                                   ],
                    CalibrationLaboratories:       [ new CalibrationLaboratory(LAB,
                                                                               I18NString.Create(Languages.en, "EM test laboratory"),
                                                                               Accreditations:  [ new Accreditation("DAkkS",
                                                                                                                    "D-K-15071-01-00",
                                                                                                                    [ QIDigitalItem.ChargingStationType, QIDigitalItem.EnergyMeterType ],
                                                                                                                    DateTimeOffset.Parse("2026-01-01T00:00:00.000Z"),
                                                                                                                    DateTimeOffset.Parse("2031-01-01T00:00:00.000Z")) ],
                                                                               Created:         Created) ],
                    ChargingStationOperators:      [ new ChargingStationOperator(GEF,
                                                                                 Created:               Created,
                                                                                 EnergyMeterTemplates:  MeterOfTemplate
                                                                                                            ? [ new EnergyMeterTemplate(MeterTemplate,
                                                                                                                                        ManufacturerId:    METERS,
                                                                                                                                        ModelId:           M500,
                                                                                                                                        HardwareRevision:  R30,
                                                                                                                                        FirmwareVersion:   F17,
                                                                                                                                        Created:           Created) ]
                                                                                                            : null,
                                                                                 ChargingPools:  [ new ChargingPool(ChargingPool_Id.Parse("DE*GEF*P1"),
                                                                                                                    Created:           Created,
                                                                                                                    ChargingStations:  [ new ChargingStation(S1,
                                                                                                                                                             ManufacturerId:    ACME,
                                                                                                                                                             ModelId:           DC300,
                                                                                                                                                             SerialNumber:      StationSerialNumber is null ? null : SerialNumber.Parse(StationSerialNumber),
                                                                                                                                                             HardwareRevision:  HardwareRevision.Parse("1.1"),
                                                                                                                                                             FirmwareVersion:   FirmwareVersion. Parse("4.3"),
                                                                                                                                                             Created:           Created,
                                                                                                                                                             EVSEs:             [ new EVSE(EVSE_Id.Parse("DE*GEF*E1*1"),
                                                                                                                                                                                           EnergyMeter:  MeterOfTemplate
                                                                                                                                                                                                             ? new EnergyMeter(Meter1,
                                                                                                                                                                                                                               SerialNumber:      SerialNumber.Parse("M500-000815"),
                                                                                                                                                                                                                               TemplateIds:       [ MeterTemplate ],
                                                                                                                                                                                                                               Created:           Created)
                                                                                                                                                                                                             : new EnergyMeter(Meter1,
                                                                                                                                                                                                                               ManufacturerId:    METERS,
                                                                                                                                                                                                                               ModelId:           M500,
                                                                                                                                                                                                                               SerialNumber:      SerialNumber.Parse("M500-000815"),
                                                                                                                                                                                                                               HardwareRevision:  R30,
                                                                                                                                                                                                                               FirmwareVersion:   F17,
                                                                                                                                                                                                                               Created:           Created),
                                                                                                                                                                                           Created:      Created) ]) ]) ]) ]).WithKeys();

        #endregion

        #region Signed(Document, Party) helpers

        private static DigitalCalibrationCertificate   SignedBy(DigitalCalibrationCertificate   Certificate, POIPartyId Party)
        {
            var (privateKey, publicKey) = TestParties.Key(Party);
            return Certificate.Sign(privateKey, publicKey.Id, COSEAlgorithm.ES256, T0);
        }

        private static DigitalDeclarationOfConformity  SignedBy(DigitalDeclarationOfConformity  Declaration, POIPartyId Party)
        {
            var (privateKey, publicKey) = TestParties.Key(Party);
            return Declaration.Sign(privateKey, publicKey.Id, COSEAlgorithm.ES256, T0);
        }

        private static DigitalCertificateOfConformity  SignedBy(DigitalCertificateOfConformity  Certificate, POIPartyId Party)
        {
            var (privateKey, publicKey) = TestParties.Key(Party);
            return Certificate.Sign(privateKey, publicKey.Id, COSEAlgorithm.ES256, T0);
        }

        #endregion

        #region LoadPoint(Name, Current, Error)

        /// <summary>
        /// The measurement error of the meter at the given current, with the maximum permissible errors of class B.
        /// </summary>
        private static DCCResult LoadPoint(String   Name,
                                           Decimal  Current,
                                           Decimal  Error)

            => new (ImmutableI18NString.Create(Languages.en, Name),
                    [ new QIDigitalQuantity(Current, @"\ampere",  RefType: "basic_nominalValue"),
                      new QIDigitalQuantity(Error,   @"\percent", RefType: "basic_measurementError",
                                            ExpandedUncertainty:  0.08m,
                                            CoverageFactor:       2,
                                            CoverageProbability:  0.95m,
                                            ToleranceLower:       -1.0m,
                                            ToleranceUpper:        1.0m,
                                            Conformity:           Math.Abs(Error) + 0.08m <= 1.0m ? QIDigitalConformity.Pass : QIDigitalConformity.Fail) ],
                    RefType: "basic_calibrationPoint");

        #endregion

        #region NewDCC(Network, Item = null, Error = -0.12)

        private static DigitalCalibrationCertificate NewDCC(RoamingNetwork  Network,
                                                            QIDigitalItem?  Item    = null,
                                                            Decimal         Error   = -0.12m)
        {

            Network.TryGetEnergyMeterById(Meter1, out var meter);

            return new DigitalCalibrationCertificate(
                       DigitalCalibrationCertificate_Id.Parse("DCC-2026-4711"),
                       LAB,
                       Item ?? QIDigitalItem.Of(meter!),
                       DateTimeOffset.Parse("2026-10-20T08:00:00Z"),
                       DateTimeOffset.Parse("2026-10-20T11:30:00Z"),
                       [ new QIDigitalPerson("Dr. Erika Mustermann", "Head of laboratory", MainSigner: true),
                         new QIDigitalPerson("Max Mustermann",       "Test engineer") ],
                       [ new DCCMeasurementResult(ImmutableI18NString.Create(Languages.en, "Measurement error of the active energy"),
                                                  [ LoadPoint("Imin",  5,   0.31m),
                                                    LoadPoint("Itr",  25,  -0.04m),
                                                    LoadPoint("Imax", 500, Error) ],
                                                  UsedMethods:          [ new QIDigitalStandard("EN 50470-3:2022", ImmutableI18NString.Create(Languages.en, "Accuracy test of static meters")) ],
                                                  InfluenceConditions:  [ new QIDigitalQuantity(23.1m, @"\degreecelsius", RefType: "basic_temperature", ExpandedUncertainty: 0.5m, CoverageFactor: 2) ]) ],
                       CountryCode:                "DE",
                       PerformanceLocation:        DCCPerformanceLocation.Customer,
                       CalibrationLaboratoryCode:  "D-K-15071-01-00",
                       Customer:                   "GraphDefined Charging",
                       OrderNumber:                "PO-2026-0042",
                       Statements:                 [ new DCCStatement(ImmutableI18NString.Create(Languages.en, "The meter conforms to its accuracy class B."),
                                                                      RefType:     "basic_conformity",
                                                                      Norm:        "EN 50470-3:2022",
                                                                      Conformity:  QIDigitalConformity.Pass) ],
                       RecalibrationDue:           DateTimeOffset.Parse("2034-12-31T23:59:59Z")
                   );

        }

        #endregion

        #region NewDCoC(Module = B, FirmwareVersions = 1.7, 1.8)

        private static DigitalCertificateOfConformity NewDCoC(FirmwareVersion[]?  FirmwareVersions   = null,
                                                              String              NotifiedBodyNumber = "0102",
                                                              QIDigitalLegislation? Legislation      = null)

            => new (TypeExamination,
                    DCoCModule.B,
                    Legislation ?? QIDigitalLegislation.MID,
                    PTB,
                    NotifiedBodyNumber,
                    QIDigitalModel.Of(METERS, M500, [ R30 ], FirmwareVersions ?? [ F17, F18 ]),
                    ValidFrom:        DateTimeOffset.Parse("2026-03-01T00:00:00Z"),
                    ValidUntil:       DateTimeOffset.Parse("2036-02-28T23:59:59Z"),
                    Revision:         1,
                    Standards:        [ new QIDigitalStandard("EN 50470-3:2022"), new QIDigitalStandard("PTB-A 50.7") ],
                    Characteristics:  [ new QIDigitalQuantity(500, @"\ampere", RefType: "mid_maximumCurrent"),
                                        new QIDigitalQuantity(5,   @"\ampere", RefType: "mid_minimumCurrent"),
                                        new QIDigitalQuantity(920, @"\volt",   RefType: "mid_ratedVoltage") ],
                    Conclusion:       ImmutableI18NString.Create(Languages.en, "The type M-500 meets the essential requirements of the MID, accuracy class B."),
                    Conditions:       [ ImmutableI18NString.Create(Languages.en, "Only with a transparency software of PTB-A 50.7.") ]);

        #endregion

        #region NewQualitySystem(Manufacturer = METERS with MI-003, Module = D)

        /// <summary>
        /// The approval of the quality system of the given manufacturer by the PTB: production, final product inspection
        /// and testing (module D) of its active electrical energy meters, by default.
        /// </summary>
        private static DigitalCertificateOfConformity NewQualitySystem(QIDigitalManufacturer?  Manufacturer   = null,
                                                                       DCoCModule              Module         = DCoCModule.D)

            => new (QualitySystem,
                    Module,
                    QIDigitalLegislation.MID,
                    PTB,
                    "0102",
                    Manufacturer ?? QIDigitalManufacturer.Of(METERS, [ QIDigitalManufacturer.Categories.MI003 ]),
                    ValidFrom:   DateTimeOffset.Parse("2026-03-01T00:00:00Z"),
                    ValidUntil:  DateTimeOffset.Parse("2029-02-28T23:59:59Z"),
                    Standards:   [ new QIDigitalStandard("EN ISO 9001:2015") ],
                    Conclusion:  ImmutableI18NString.Create(Languages.en, "The quality system of METERS meets Annex II, module D, of the MID."),
                    Conditions:  [ ImmutableI18NString.Create(Languages.en, "Subject to the surveillance of the notified body.") ]);

        #endregion

        #region NewDDoC(FirmwareVersions = 1.7, WithQualitySystem = false)

        private static DigitalDeclarationOfConformity NewDDoC(FirmwareVersion[]?  FirmwareVersions    = null,
                                                              Boolean             WithQualitySystem   = false)

            => new (DigitalDeclarationOfConformity_Id.Parse("DoC-M500-2026-01"),
                    QIDigitalModel.Of(METERS, M500, [ R30 ], FirmwareVersions ?? [ F17 ]),
                    [ QIDigitalLegislation.MID, QIDigitalLegislation.EMC, QIDigitalLegislation.RoHS ],
                    "Jena",
                    new QIDigitalPerson("Jane Doe", "Managing director"),
                    Standards:              [ new QIDigitalStandard("EN 50470-1:2022"), new QIDigitalStandard("EN 50470-3:2022") ],
                    NotifiedBodies:         [ new DDoCNotifiedBody(PTB, "0102", DCoCModule.B, TypeExamination,
                                                                   ImmutableI18NString.Create(Languages.en, "EU-type examination")),
                                              .. WithQualitySystem
                                                     ? new[] { new DDoCNotifiedBody(PTB, "0102", DCoCModule.D, QualitySystem,
                                                                                    ImmutableI18NString.Create(Languages.en, "Approval of the quality system")) }
                                                     : [] ],
                    AdditionalInformation:  ImmutableI18NString.Create(Languages.en, "Accuracy class B."));

        #endregion


        #region A_DCC_is_signed_by_its_calibration_laboratory_and_matches_its_meter()

        [Test]
        public void A_DCC_is_signed_by_its_calibration_laboratory_and_matches_its_meter()
        {

            var network  = NewNetwork();
            var dcc      = SignedBy(NewDCC(network), TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dcc.TryVerify(network, out var error, T0),  Is.True, error);
                Assert.That(dcc.Passes,                                 Is.True);
                Assert.That(dcc.MainSigner?.Name,                       Is.EqualTo("Dr. Erika Mustermann"));
                Assert.That(dcc.IsDueAt(T0),                            Is.False);
                Assert.That(dcc.IsDueAt(dcc.RecalibrationDue!.Value),   Is.True);
                Assert.That(dcc.Item.SerialNumber,                      Is.EqualTo(SerialNumber.Parse("M500-000815")));
                Assert.That(dcc.Signature!.SignedAt,                    Is.EqualTo(T0));
                Assert.That(dcc.Digest,                                 Does.Match("^[0-9a-f]{64}$"));
            }

        }

        #endregion

        #region A_DCC_reads_back_what_it_writes_and_its_signature_with_it()

        [Test]
        public void A_DCC_reads_back_what_it_writes_and_its_signature_with_it()
        {

            var network  = NewNetwork();
            var dcc      = SignedBy(NewDCC(network), TestParties.Party(LAB));
            var text     = dcc.ToJSON().ToString(Formatting.Indented);

            Assert.That(DigitalCalibrationCertificate.TryParse(text, out var parsed, out var parseError), Is.True, parseError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(JToken.DeepEquals(parsed!.ToJSON(), dcc.ToJSON()),  Is.True);
                Assert.That(parsed.Digest,                                      Is.EqualTo(dcc.Digest));
                Assert.That(parsed.TryVerify(network, out var error, T0),       Is.True, error);
                Assert.That(text,                                               Does.Contain("\"@context\": \"https://open.charging.cloud/contexts/wwcp/qiDigital/digitalCalibrationCertificate/v1\""));
                Assert.That(text,                                               Does.Contain("\"value\": -0.12"));
                Assert.That(text,                                               Does.Contain("\"coverageProbability\": 0.95"));
            }

        }

        #endregion

        #region A_changed_or_foreign_signed_DCC_is_refused()

        [Test]
        public void A_changed_or_foreign_signed_DCC_is_refused()
        {

            var network  = NewNetwork();
            var dcc      = SignedBy(NewDCC(network), TestParties.Party(LAB));

            // The measurement error at Imax changed after signing.
            var json     = dcc.ToJSON();
            json["measurementResults"]![0]!["results"]![2]!["quantities"]![1]!["value"] = 0.12m;

            Assert.That(DigitalCalibrationCertificate.TryParse(json, out var changed, out var parseError), Is.True, parseError);

            var byPTB    = SignedBy(NewDCC(network), TestParties.Party(PTB));
            var unsigned = NewDCC(network);
            var (_, labKey) = TestParties.Key(TestParties.Party(LAB));
            var infraKey = new POIPublicKey(labKey.Key, Usages: [ POIKeyUsages.Infrastructure ]);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(changed!.TryVerify(network, out var error1),       Is.False);
                Assert.That(error1,                                            Does.Contain("The signature of the digital calibration certificate 'DCC-2026-4711' is invalid"));

                Assert.That(byPTB.TryVerify(network, out var error2),          Is.False);
                Assert.That(error2,                                            Does.Contain("is no signing key of the calibration laboratory 'EM-LAB'"));

                Assert.That(unsigned.TryVerify(network, out var error3),       Is.False);
                Assert.That(error3,                                            Does.Contain("is not signed"));

                Assert.That(dcc.TryVerify([ infraKey ], out var error4),       Is.False);
                Assert.That(error4,                                            Does.Contain("may not sign 'calibrationCertificates'"));

            }

        }

        #endregion

        #region A_DCC_of_a_meter_changed_since_is_refused()

        [Test]
        public void A_DCC_of_a_meter_changed_since_is_refused()
        {

            var network      = NewNetwork();
            network.TryGetEnergyMeterById(Meter1, out var meter);

            var otherMeter   = new EnergyMeter(Meter1, ManufacturerId: METERS, ModelId: M500, SerialNumber: SerialNumber.Parse("M500-000815"), HardwareRevision: R30, FirmwareVersion: F18, Created: Created);
            var newFirmware  = SignedBy(NewDCC(network, QIDigitalItem.Of(otherMeter)), TestParties.Party(LAB));
            var unknown      = SignedBy(NewDCC(network, QIDigitalItem.Of(new EnergyMeter(EnergyMeter_Id.Parse("meter-9"), Created: Created))), TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(newFirmware.TryVerify(network, out var error1),  Is.False);
                Assert.That(error1,                                          Is.EqualTo("The energy meter 'meter-1' runs the firmware version '1.7', not '1.8'!"));

                Assert.That(unknown.TryVerify(network, out var error2),      Is.False);
                Assert.That(error2,                                          Does.Contain("The energy meter 'meter-9' is none of the roaming network 'rn1'"));

                Assert.That(NewDCC(network, Error: -0.95m).Passes,           Is.False);

            }

        }

        #endregion

        #region A_DCC_of_a_charging_station_matches_it_as_it_is_at_runtime()

        [Test]
        public void A_DCC_of_a_charging_station_matches_it_as_it_is_at_runtime()
        {

            var network = NewNetwork();
            network.TryGetChargingStationOperatorById(GEF, out var gef);
            gef!.TryGetEffectiveChargingStation(S1, out var station);

            var dcc     = SignedBy(NewDCC(network, QIDigitalItem.Of(station!)), TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dcc.TryVerify(network, out var error, T0),  Is.True, error);
                Assert.That(dcc.Item.Type,                              Is.EqualTo(nameof(ChargingStation)));
                Assert.That(dcc.Item.SerialNumber,                      Is.EqualTo(SerialNumber.Parse("DC300-0001")));
                Assert.That(dcc.Item.FirmwareVersion,                   Is.EqualTo(FirmwareVersion.Parse("4.3")));
            }

        }

        #endregion

        #region A_DCC_of_a_charging_station_is_one_of_its_serial_number()

        /// <summary>
        /// csharp-review 23: the serial number of a charging station is the one the roaming network gives it, not the one
        /// of its certificate - a station replaced by another one of the same identification, model and versions, or one
        /// naming no serial number, is not the one calibrated.
        /// </summary>
        [Test]
        public void A_DCC_of_a_charging_station_is_one_of_its_serial_number()
        {

            var network = NewNetwork();
            network.TryGetChargingStationOperatorById(GEF, out var gef);
            gef!.TryGetEffectiveChargingStation(S1, out var station);

            var dcc     = SignedBy(NewDCC(network, QIDigitalItem.Of(station!)), TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(dcc.TryVerify(NewNetwork(StationSerialNumber: "DC300-0002"), out var error1, T0),  Is.False);
                Assert.That(error1,                                                                           Is.EqualTo("The charging station 'DE*GEF*S1' has the serial number 'DC300-0002', not 'DC300-0001'!"));

                Assert.That(dcc.TryVerify(NewNetwork(StationSerialNumber: null),         out var error2, T0),  Is.False);
                Assert.That(error2,                                                                           Is.EqualTo("The charging station 'DE*GEF*S1' has the serial number '', not 'DC300-0001'!"));

            }

        }

        #endregion

        #region A_DCC_of_an_energy_meter_matches_it_as_it_is_at_runtime()

        [Test]
        public void A_DCC_of_an_energy_meter_matches_it_as_it_is_at_runtime()
        {

            // The meter names only its serial number and its template; its manufacturer, model, hardware revision and
            // firmware version are the template's.
            var network = NewNetwork(MeterOfTemplate: true);
            network.TryGetChargingStationOperatorById(GEF, out var gef);
            gef!.TryGetEffectiveEVSE(EVSE_Id.Parse("DE*GEF*E1*1"), out var evse);

            var dcc     = SignedBy(NewDCC(network, QIDigitalItem.Of(evse!.EnergyMeter!)), TestParties.Party(LAB));
            var dcoc    = SignedBy(NewDCoC(), TestParties.Party(PTB));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dcc.TryVerify(network, out var error1, T0),  Is.True, error1);
                Assert.That(dcc.Item.ModelId,                            Is.EqualTo(M500.ToString()));
                Assert.That(dcc.Item.FirmwareVersion,                    Is.EqualTo(F17));
                Assert.That(dcoc.TryCover(dcc.Item, out var error2),     Is.True, error2);
            }

        }

        #endregion

        #region A_DCoC_of_a_notified_body_covers_its_model_and_the_meters_of_it()

        [Test]
        public void A_DCoC_of_a_notified_body_covers_its_model_and_the_meters_of_it()
        {

            var network  = NewNetwork();
            network.TryGetEnergyMeterById(Meter1, out var meter);

            var dcoc     = SignedBy(NewDCoC(), TestParties.Party(PTB));

            Assert.That(DigitalCertificateOfConformity.TryParse(dcoc.ToJSON().ToString(), out var parsed, out var parseError), Is.True, parseError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dcoc.  TryVerify(network, out var error1, T0),                       Is.True, error1);
                Assert.That(parsed!.TryVerify(network, out var error2, T0),                      Is.True, error2);
                Assert.That(parsed.Digest,                                                       Is.EqualTo(dcoc.Digest));
                Assert.That(dcoc.  TryCover(QIDigitalItem.Of(meter!), out var error3),           Is.True, error3);
                Assert.That(dcoc.  IsValidAt(DateTimeOffset.Parse("2036-03-01T00:00:00Z")),      Is.False);
                Assert.That(dcoc.  DocumentText,                                                 Is.EqualTo("the digital certificate of conformity 'DE-26-M-PTB-0042' revision 1"));
            }

        }

        #endregion

        #region A_DCoC_is_refused_where_its_body_does_not_fit()

        [Test]
        public void A_DCoC_is_refused_where_its_body_does_not_fit()
        {

            var network       = NewNetwork();

            var byLab         = SignedBy(NewDCoC(), TestParties.Party(LAB));
            var wrongNumber   = SignedBy(NewDCoC(NotifiedBodyNumber: "0103"), TestParties.Party(PTB));
            var underCRA      = SignedBy(NewDCoC(Legislation: QIDigitalLegislation.CRA), TestParties.Party(PTB));
            var newFirmware   = SignedBy(NewDCoC([ F17, FirmwareVersion.Parse("2.0") ]), TestParties.Party(PTB));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(byLab.      TryVerify(network, out var error1),                                    Is.False);
                Assert.That(error1,                                                                            Does.Contain("is no signing key of the conformity assessment body 'PTB'"));

                Assert.That(wrongNumber.TryVerify(network, out var error2),                                    Is.False);
                Assert.That(error2,                                                                            Does.Contain("is the notified body '0102', not '0103'"));

                Assert.That(underCRA.   TryVerify(network, out var error3),                                    Is.False);
                Assert.That(error3,                                                                            Does.Contain("is not notified for the CRA"));

                Assert.That(newFirmware.TryVerify(network, out var error4),                                    Is.False);
                Assert.That(error4,                                                                            Is.EqualTo("The firmware version '2.0' is none of the model 'M-500' of 'METERS'!"));

                Assert.That(SignedBy(NewDCoC(), TestParties.Party(PTB)).TryVerify(network, out var error5, DateTimeOffset.Parse("2036-03-01T00:00:00Z")), Is.False);
                Assert.That(error5,                                                                            Does.Contain("is not valid at 2036-03-01T00:00:00.000Z"));

            }

        }

        #endregion

        #region A_DDoC_of_its_manufacturer_names_the_DCoC_of_its_notified_body()

        [Test]
        public void A_DDoC_of_its_manufacturer_names_the_DCoC_of_its_notified_body()
        {

            var network  = NewNetwork();
            var ddoc     = SignedBy(NewDDoC(), TestParties.Party(METERS));
            var dcoc     = SignedBy(NewDCoC(), TestParties.Party(PTB));

            Assert.That(DigitalDeclarationOfConformity.TryParse(ddoc.ToJSON().ToString(), out var parsed, out var parseError), Is.True, parseError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(ddoc.   TryVerify(network, out var error1, T0),  Is.True, error1);
                Assert.That(parsed!.TryVerify(network, out var error2, T0),  Is.True, error2);
                Assert.That(parsed. Digest,                                  Is.EqualTo(ddoc.Digest));
                Assert.That(ddoc.   TryVerify(dcoc, out var error3),         Is.True, error3);
                Assert.That(ddoc.   Legislations.Select(legislation => legislation.Name),
                                                                             Is.EqualTo(new[] { "MID", "EMC", "RoHS" }));
            }

        }

        #endregion

        #region A_DDoC_is_refused_where_it_does_not_fit()

        [Test]
        public void A_DDoC_is_refused_where_it_does_not_fit()
        {

            var network     = NewNetwork();
            var byOthers    = SignedBy(NewDDoC(), TestParties.Party(OTHERS));
            var newFirmware = SignedBy(NewDDoC([ F17, F18 ]), TestParties.Party(METERS));
            var narrowDCoC  = SignedBy(NewDCoC([ F17 ]),      TestParties.Party(PTB));
            var otherDCoC   = new DigitalCertificateOfConformity(DigitalCertificateOfConformity_Id.Parse("DE-26-M-PTB-0043"), DCoCModule.B, QIDigitalLegislation.MID, PTB, "0102",
                                                                 QIDigitalModel.Of(METERS, M500, [ R30 ], [ F17 ]), Created);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(byOthers.   TryVerify(network, out var error1),     Is.False);
                Assert.That(error1,                                             Does.Contain("is no signing key of the energy meter manufacturer 'METERS'"));

                Assert.That(newFirmware.TryVerify(network, out var error2),     Is.True, error2);
                Assert.That(newFirmware.TryVerify(narrowDCoC, out var error3),  Is.False);
                Assert.That(error3,                                             Does.Contain("does not cover the firmware version '1.8'"));

                Assert.That(newFirmware.TryVerify(otherDCoC, out var error4),   Is.False);
                Assert.That(error4,                                             Does.Contain("names no certificate 'DE-26-M-PTB-0043'"));

            }

        }

        #endregion

        #region A_DCoC_of_module_D_approves_the_quality_system_of_its_manufacturer()

        [Test]
        public void A_DCoC_of_module_D_approves_the_quality_system_of_its_manufacturer()
        {

            var network  = NewNetwork();
            network.TryGetEnergyMeterById(Meter1, out var meter);

            var dcoc     = SignedBy(NewQualitySystem(), TestParties.Party(PTB));
            var json     = dcoc.ToJSON();
            var ddoc     = SignedBy(NewDDoC(WithQualitySystem: true), TestParties.Party(METERS));

            Assert.That(DigitalCertificateOfConformity.TryParse(json.ToString(), out var parsed, out var parseError), Is.True, parseError);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(dcoc.   TryVerify(network, out var error1, T0),                 Is.True, error1);
                Assert.That(parsed!.TryVerify(network, out var error2, T0),                 Is.True, error2);
                Assert.That(JToken.DeepEquals(parsed.ToJSON(), json),                       Is.True);
                Assert.That(parsed. Digest,                                                 Is.EqualTo(dcoc.Digest));
                Assert.That(parsed. Model,                                                  Is.Null);
                Assert.That(parsed. Manufacturer!.EnergyMeterManufacturerId,                Is.EqualTo(METERS));
                Assert.That(parsed. Manufacturer!.Scope,                                    Is.EqualTo(new[] { "MI-003" }));
                Assert.That(json.   ContainsKey("model"),                                   Is.False);
                Assert.That(json["manufacturer"]!.ToString(Formatting.None),                Is.EqualTo("""{"type":"EnergyMeterManufacturer","manufacturerId":"METERS","scope":["MI-003"]}"""));

                // It covers the meters of its manufacturer, whatever their model; the declaration names it with the type
                // examination, and checks each.
                Assert.That(dcoc.   TryCover(QIDigitalItem.Of(meter!), out var error3),     Is.True, error3);
                Assert.That(ddoc.   TryVerify(network, out var error4, T0),                 Is.True, error4);
                Assert.That(ddoc.   TryVerify(dcoc, out var error5),                        Is.True, error5);
                Assert.That(ddoc.   TryVerify(SignedBy(NewDCoC(), TestParties.Party(PTB)), out var error6),
                                                                                            Is.True, error6);

                Assert.That(DCoCModule.D. ApprovesQualitySystem(),                          Is.True);
                Assert.That(DCoCModule.H1.ApprovesQualitySystem(),                          Is.True);
                Assert.That(DCoCModule.B. ApprovesQualitySystem(),                          Is.False);
                Assert.That(DCoCModule.F. ApprovesQualitySystem(),                          Is.False);

            }

        }

        #endregion

        #region A_DCoC_names_a_model_or_a_manufacturer_as_its_module_requires()

        [Test]
        public void A_DCoC_names_a_model_or_a_manufacturer_as_its_module_requires()
        {

            var typeExamination  = NewDCoC().ToJSON();
            var qualitySystem    = NewQualitySystem().ToJSON();

            // Module D with the model of the type examination instead of its manufacturer, module B with the manufacturer
            // instead of its model, and one with both.
            var dWithModel       = (JObject) qualitySystem.DeepClone();
            dWithModel.Remove("manufacturer");
            dWithModel["model"]           = typeExamination["model"]!.DeepClone();

            var bWithManufacturer = (JObject) typeExamination.DeepClone();
            bWithManufacturer.Remove("model");
            bWithManufacturer["manufacturer"] = qualitySystem["manufacturer"]!.DeepClone();

            var both             = (JObject) typeExamination.DeepClone();
            both["manufacturer"]          = qualitySystem["manufacturer"]!.DeepClone();

            var neither          = (JObject) qualitySystem.DeepClone();
            neither.Remove("manufacturer");

            using (Assert.EnterMultipleScope())
            {

                Assert.That(() => new DigitalCertificateOfConformity(QualitySystem, DCoCModule.D, QIDigitalLegislation.MID, PTB, "0102",
                                                                     QIDigitalModel.Of(METERS, M500, [ R30 ], [ F17 ]), Created),
                            Throws.ArgumentException.With.Message.Contains("of the module D approves the quality system of a manufacturer and names it, not a model"));

                Assert.That(() => NewQualitySystem(Module: DCoCModule.B),
                            Throws.ArgumentException.With.Message.Contains("of the module B is for a model and names it, not a manufacturer"));

                Assert.That(() => QIDigitalManufacturer.Of(METERS, []),
                            Throws.ArgumentException.With.Message.Contains("names at least one category of its scope"));

                Assert.That(() => QIDigitalManufacturer.Of(METERS, [ "MI-003", "MI-003" ]),
                            Throws.ArgumentException.With.Message.Contains("must not be given twice"));

                Assert.That(DigitalCertificateOfConformity.TryParse(dWithModel,        out _, out var error1),  Is.False);
                Assert.That(error1,                                                                             Is.EqualTo("The digital certificate of conformity 'DE-26-QS-PTB-0007' of the module D approves the quality system of a manufacturer and names it, not a model!"));

                Assert.That(DigitalCertificateOfConformity.TryParse(bWithManufacturer, out _, out var error2),  Is.False);
                Assert.That(error2,                                                                             Is.EqualTo("The digital certificate of conformity 'DE-26-M-PTB-0042' of the module B is for a model and names it, not a manufacturer!"));

                Assert.That(DigitalCertificateOfConformity.TryParse(both,              out _, out var error3),  Is.False);
                Assert.That(error3,                                                                             Does.Contain("is for a model and names it, not a manufacturer"));

                Assert.That(DigitalCertificateOfConformity.TryParse(neither,           out _, out var error4),  Is.False);
                Assert.That(error4,                                                                             Does.Contain("requires the manufacturer whose quality system it approves"));

                Assert.That(QIDigitalManufacturer.TryParse(JObject.Parse("""{ "type": "EnergyMeterManufacturer", "manufacturerId": "METERS", "scope": [ "MI-003" ], "modelId": "M-500" }"""), out _, out var error5), Is.False);
                Assert.That(error5,                                                                             Is.EqualTo("Unknown property 'modelId' of a manufacturer!"));

            }

        }

        #endregion

        #region A_DCoC_of_a_quality_system_is_refused_where_its_manufacturer_does_not_fit()

        [Test]
        public void A_DCoC_of_a_quality_system_is_refused_where_its_manufacturer_does_not_fit()
        {

            var network      = NewNetwork();
            network.TryGetChargingStationOperatorById(GEF, out var gef);
            gef!.TryGetEffectiveChargingStation(S1, out var station);

            var unknown      = SignedBy(NewQualitySystem(QIDigitalManufacturer.Of(EnergyMeterManufacturer_Id.    Parse("NOBODY"), [ "MI-003" ])), TestParties.Party(PTB));
            var wrongKind    = SignedBy(NewQualitySystem(QIDigitalManufacturer.Of(ChargingStationManufacturer_Id.Parse("METERS"), [ "MI-003" ])), TestParties.Party(PTB));
            var ofOthers     = SignedBy(NewQualitySystem(QIDigitalManufacturer.Of(OTHERS,                                         [ "MI-003" ])), TestParties.Party(PTB));
            var stations     = SignedBy(NewQualitySystem(QIDigitalManufacturer.Of(ACME,                                           [ "MI-003" ])), TestParties.Party(PTB));
            var ddoc         = SignedBy(NewDDoC(WithQualitySystem: true), TestParties.Party(METERS));
            var otherMeter   = QIDigitalItem.Of(new EnergyMeter(EnergyMeter_Id.Parse("meter-9"), ManufacturerId: OTHERS, Created: Created));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(unknown.   TryVerify(network, out var error1, T0),                       Is.False);
                Assert.That(error1,                                                                  Is.EqualTo("The energy meter manufacturer 'NOBODY' is none of the roaming network 'rn1'!"));

                Assert.That(wrongKind. TryVerify(network, out var error2, T0),                       Is.False);
                Assert.That(error2,                                                                  Is.EqualTo("The charging station manufacturer 'METERS' is none of the roaming network 'rn1'!"));

                Assert.That(ofOthers.  TryVerify(network, out var error3, T0),                       Is.True, error3);
                Assert.That(ddoc.      TryVerify(ofOthers, out var error4),                          Is.False);
                Assert.That(error4,                                                                  Is.EqualTo("The certificate 'DE-26-QS-PTB-0007' approves the quality system of the energy meter manufacturer 'OTHERS', not of the energy meter manufacturer 'METERS' of the digital declaration of conformity 'DoC-M500-2026-01'!"));

                Assert.That(ofOthers.  TryCover(otherMeter, out var error5),                         Is.True, error5);
                Assert.That(NewQualitySystem().TryCover(otherMeter, out var error6),                 Is.False);
                Assert.That(error6,                                                                  Is.EqualTo("The energy meter 'meter-9' is none of 'METERS'!"));

                // A charging station manufacturer whose scope is the meters of the MID: its stations are none of it.
                Assert.That(stations.  TryVerify(network, out var error7, T0),                       Is.True, error7);
                Assert.That(stations.  TryCover(QIDigitalItem.Of(station!), out var error8),         Is.False);
                Assert.That(error8,                                                                  Is.EqualTo("The charging station 'DE*GEF*S1' is of no category of the scope MI-003 of the quality system of the charging station manufacturer 'ACME'!"));

            }

        }

        #endregion

        #region Invalid_documents_are_refused()

        [Test]
        public void Invalid_documents_are_refused()
        {

            var network  = NewNetwork();
            var dcc      = NewDCC(network).ToJSON();

            JObject With(JObject JSON, String Property, JToken? Value)
            {
                var copy = (JObject) JSON.DeepClone();
                if (Value is null) copy.Remove(Property); else copy[Property] = Value;
                return copy;
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(DigitalCalibrationCertificate.TryParse(With(dcc, "unsigned", "x"), out _, out var error1),                                  Is.False);
                Assert.That(error1,                                                                                                                      Is.EqualTo("Unknown property 'unsigned' of a digital calibration certificate!"));

                Assert.That(DigitalCalibrationCertificate.TryParse(With(dcc, "@context", DigitalCertificateOfConformity.JSONLDContext), out _, out var error2), Is.False);
                Assert.That(error2,                                                                                                                      Does.Contain("must be 'https://open.charging.cloud/contexts/wwcp/qiDigital/digitalCalibrationCertificate/v1'"));

                Assert.That(DigitalCalibrationCertificate.TryParse(With(dcc, "measurementResults", new JArray()), out _, out var error3),                Is.False);
                Assert.That(error3,                                                                                                                      Does.Contain("requires at least one measurement result"));

                Assert.That(DigitalCalibrationCertificate.TryParse(With(dcc, "beginPerformanceDate", "2026-10-20"), out _, out var error4),             Is.False);
                Assert.That(error4,                                                                                                                      Does.Contain("must be written as yyyy-MM-ddTHH:mm:ss.fffZ"));

                Assert.That(DigitalCalibrationCertificate.TryParse(With(dcc, "countryCode", "de"), out _, out _),                                       Is.False);

                Assert.That(() => new QIDigitalQuantity(1, @"\percent", CoverageFactor: 2),                                                             Throws.ArgumentException.With.Message.Contains("is one of an expanded uncertainty"));
                Assert.That(() => new QIDigitalQuantity(1, @"\percent", ExpandedUncertainty: 0.1m, CoverageProbability: 1.5m),                          Throws.ArgumentException.With.Message.Contains("at most 1"));
                Assert.That(() => QIDigitalModel.Of(METERS, M500, [ R30 ], []),                                                                         Throws.ArgumentException.With.Message.Contains("names at least one firmware version"));
                Assert.That(() => new DDoCNotifiedBody(PTB, "102"),                                                                                     Throws.ArgumentException.With.Message.Contains("four digits"));

                Assert.That(QIDigitalModel.TryParse(JObject.Parse("""{ "type": "EnergyMeterModel", "manufacturerId": "METERS", "modelId": "M-500", "hardwareRevisions": [ "3.0" ], "firmwareVersions": [ " 1.7" ] }"""), out _, out var error5), Is.False);
                Assert.That(error5,                                                                                                                      Is.EqualTo("Invalid firmware version ' 1.7'!"));

            }

        }

        #endregion

        #region Texts_of_no_language_or_no_text_are_refused()

        /// <summary>
        /// A text of a QI-Digital document under a key that is no language, or one that is no text, is refused while
        /// reading: left out, it would be no part of what is signed, and travel with a signed document unsigned
        /// (WWCPPOIConformanceTests D10). A language written in upper case is the language, written back in lower case.
        /// </summary>
        [Test]
        public void Texts_of_no_language_or_no_text_are_refused()
        {

            var network  = NewNetwork();
            var dcc      = SignedBy(NewDCC(network), TestParties.Party(LAB)).ToJSON();
            var dcoc     = NewDCoC().ToJSON();

            JObject WithName(String Language, JToken Text, Boolean Instead = false)
            {
                var copy  = (JObject) dcc.DeepClone();
                var name  = (JObject) copy["measurementResults"]![0]!["name"]!;
                if (Instead) name.RemoveAll();
                name[Language] = Text;
                return copy;
            }

            var condition = (JObject) dcoc.DeepClone();
            ((JObject) condition["conditions"]![0]!)["xx"] = "Nur mit einer Transparenzsoftware nach PTB-A 50.7.";

            using (Assert.EnterMultipleScope())
            {

                Assert.That(DigitalCalibrationCertificate. TryParse(WithName("xx", "Messfehler der Wirkenergie"), out _, out var error1),  Is.False);
                Assert.That(error1,                                                                                                      Does.EndWith("JSON property 'name' (name of a measurement) could not be parsed: 'xx' is no language!"));

                Assert.That(DigitalCalibrationCertificate. TryParse(WithName("de", 5),                            out _, out var error2),  Is.False);
                Assert.That(error2,                                                                                                      Does.EndWith("JSON property 'name' (name of a measurement) could not be parsed: the text in 'de' must be a text!"));

                // A language by its name, not by its number.
                Assert.That(DigitalCalibrationCertificate. TryParse(WithName("1", "Measurement error"),           out _, out var error3),  Is.False);
                Assert.That(error3,                                                                                                      Does.EndWith("'1' is no language!"));

                Assert.That(DigitalCalibrationCertificate. TryParse(WithName("EN", "Measurement error"),          out _, out var error4),  Is.False);
                Assert.That(error4,                                                                                                      Does.EndWith("the language 'en' is given twice!"));

                Assert.That(DigitalCertificateOfConformity.TryParse(condition,                                    out _, out var error5),  Is.False);
                Assert.That(error5,                                                                                                      Does.EndWith("'xx' is no language!"));

                // In upper case, as signed in lower case.
                Assert.That(DigitalCalibrationCertificate. TryParse(WithName("EN", "Measurement error of the active energy", Instead: true), out var upper, out var error6), Is.True, error6);
                Assert.That(upper!.TryVerify(network, out var error7, T0),                                                               Is.True, error7);

            }

        }

        #endregion

        #region Bundle_and_station_proof_verification_cover_full_metrological_chain_and_policy_refusals()

        [Test]
        public void Bundle_and_station_proof_verification_cover_full_metrological_chain_and_policy_refusals()
        {

            var network        = NewNetwork(MeterOfTemplate: true).WithKeyStatement();
            var anchor         = network.TrustAnchor();
            var history        = RoamingNetworkHistory.Start(network);
            history.AttestationSigners = [ network.OperatorSigner() ];
            Assert.That(history.TryAttest(out _, out var attestError, T0), Is.True, attestError);

            network.TryGetChargingStationOperatorById(GEF, out var cso);
            cso!.TryGetEffectiveEVSE(EVSE_Id.Parse("DE*GEF*E1*1"), out var effectiveEvse);
            var effectiveMeterItem = QIDigitalItem.Of(effectiveEvse!.EnergyMeter!);

            var typeExam       = SignedBy(NewDCoC(),                                      TestParties.Party(PTB)).   ToJSON();
            var qualitySystem  = SignedBy(NewQualitySystem(),                             TestParties.Party(PTB)).   ToJSON();
            var declaration    = SignedBy(NewDDoC(WithQualitySystem: true),               TestParties.Party(METERS)).ToJSON();
            var calibration    = SignedBy(NewDCC(network, effectiveMeterItem),            TestParties.Party(LAB)).   ToJSON();
            var allDocs        = new[] { typeExam, qualitySystem, declaration, calibration };

            var bodyIds        = VerifiedQIDigitalBundle.RequiredConformityAssessmentBodyIds(allDocs);
            var labIds         = VerifiedQIDigitalBundle.RequiredCalibrationLaboratoryIds(allDocs);
            Assert.That(bodyIds.Select(id => id.ToString()), Is.EqualTo(new[] { "PTB" }));
            Assert.That(labIds. Select(id => id.ToString()), Is.EqualTo(new[] { "EM-LAB" }));

            // Station proof WITHOUT conformityAssessmentBodyIds and calibrationLaboratoryIds omits PTB and EM-LAB -> refused.
            Assert.That(history.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var plainProof, out var plainErr, At: T0), Is.True, plainErr);
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, plainProof!, allDocs, out _, out var missingBodyError, T0, EVSEId: "DE*GEF*E1*1"), Is.False);
            Assert.That(missingBodyError, Does.Contain("PTB"));

            // Station proof WITH conformityAssessmentBodyIds but WITHOUT calibrationLaboratoryIds omits EM-LAB -> refused.
            Assert.That(history.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var bodiesProof, out var bodiesErr, At: T0, ConformityAssessmentBodyIds: bodyIds), Is.True, bodiesErr);
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, bodiesProof!, allDocs, out _, out var missingLabError, T0, EVSEId: "DE*GEF*E1*1"), Is.False);
            Assert.That(missingLabError, Is.EqualTo("The calibration laboratory 'EM-LAB' of the digital calibration certificate 'DCC-2026-4711' is not one of the roaming network 'rn1'!"));

            // Station proof WITH conformityAssessmentBodyIds and calibrationLaboratoryIds includes PTB and EM-LAB -> full metrological chain verified!
            Assert.That(history.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var proof, out var proofErr, At: T0, ConformityAssessmentBodyIds: bodyIds, CalibrationLaboratoryIds: labIds), Is.True, proofErr);
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor,
                                                          proof!,
                                                          allDocs,
                                                          out var proofBundle,
                                                          out var bundleError,
                                                          T0,
                                                          EVSEId: "DE*GEF*E1*1",
                                                          Policy: new QIDigitalBundlePolicy(RequireTypeExamination:         true,
                                                                                            RequireQualitySystemApproval:   true,
                                                                                            RequireDeclarationOfConformity: true,
                                                                                            RequireCalibrationCertificate:  true)),
                        Is.True, bundleError);

            Assert.That(VerifiedQIDigitalBundle.TryVerify(network,
                                                          allDocs,
                                                          out var netBundle,
                                                          out var netBundleError,
                                                          T0,
                                                          EVSEId: "DE*GEF*E1*1"),
                        Is.True, netBundleError);

            // Missing referenced quality-system certificate in bundle -> refused by default.
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, proof!, [ typeExam, declaration, calibration ], out _, out var missingCertErr, T0, EVSEId: "DE*GEF*E1*1"), Is.False);
            Assert.That(missingCertErr, Does.Contain("DE-26-QS-PTB-0007"));

            // Failing DCC conformity -> refused when RequirePassingCalibration is true.
            var failingDcc = SignedBy(NewDCC(network, effectiveMeterItem, Error: 1.50m), TestParties.Party(LAB)).ToJSON();
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, proof!, [ typeExam, qualitySystem, declaration, failingDcc ], out _, out var failErr, T0, EVSEId: "DE*GEF*E1*1"), Is.False);
            Assert.That(failErr, Does.Contain("does not pass"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(proofBundle!.TrustSource,      Is.EqualTo(QIDigitalTrustSource.StationProof));
                Assert.That(proofBundle.ComplianceLevel,   Is.EqualTo(QIDigitalComplianceLevel.FullMetrologicalChain));
                Assert.That(proofBundle.TargetItem?.Id,    Is.EqualTo("meter-1"));
                Assert.That(proofBundle.Documents,         Has.Length.EqualTo(4));
                Assert.That(proofBundle.ValidUntil,        Is.EqualTo(T0.AddMinutes(15))); // capped by 15-minute root attestation

                Assert.That(netBundle!.TrustSource,        Is.EqualTo(QIDigitalTrustSource.RoamingNetwork));
                Assert.That(netBundle.ComplianceLevel,     Is.EqualTo(QIDigitalComplianceLevel.FullMetrologicalChain));
                Assert.That(netBundle.ValidUntil,          Is.EqualTo(DateTimeOffset.Parse("2029-02-28T23:59:59Z"))); // capped by quality-system D-CoC ValidUntil
            }

        }

        #endregion

        #region A_whole_number_beyond_Int64_is_refused_in_words(Written, Refusal)

        /// <summary>
        /// A number of a quantity whose value is a whole number beyond Int64, above or below, however it is written, is
        /// refused, saying so with the whole number, rather than by the runtime failing to cast it (conformance vector
        /// qid-calibration-number-beyond-int64).
        /// </summary>
        [TestCase("9223372036854775808",            "The coverage factor 9223372036854775808 is beyond the whole numbers WWCP_POI holds (Int64)!")]
        [TestCase("-9223372036854775809",           "The coverage factor -9223372036854775809 is beyond the whole numbers WWCP_POI holds (Int64)!")]
        [TestCase("123456789012345678901234567890", "The coverage factor 123456789012345678901234567890 is beyond the whole numbers WWCP_POI holds (Int64)!")]
        [TestCase("9223372036854775808.0",          "The coverage factor 9223372036854775808 is beyond the whole numbers WWCP_POI holds (Int64)!")]
        [TestCase("9.223372036854775808E18",        "The coverage factor 9223372036854775808 is beyond the whole numbers WWCP_POI holds (Int64)!")]
        [TestCase("9223372036854775807",            null)]
        [TestCase("1.5E3",                          null)]
        public void A_whole_number_beyond_Int64_is_refused_in_words(String Written, String? Refusal)
        {

            // Read as the text of a document is read: decimals exact.
            var json = (JObject) POIJSON.Read(
                           $$"""{"refType": "basic_measurementError", "value": 0.42, "unit": "percent", "expandedUncertainty": 0.08, "coverageFactor": {{Written}}, "coverageProbability": 0.95}"""
                       );

            var parsed = QIDigitalQuantity.TryParse(json, out _, out var error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(parsed,  Is.EqualTo(Refusal is null), error);
                Assert.That(error,   Is.EqualTo(Refusal));
            }

        }

        #endregion

    }

}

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

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// Deterministic charging session cost calculation (SPECIFICATION.md, section 14.8, "wwcp-poi-tariff-calculation/v1").
    /// </summary>
    [TestFixture]
    public class ChargingSessionCostTests
    {

        [Test]
        public void Calculates_typed_tariff_and_discount_offer_from_start_and_end_readings()
        {

            var created = DateTimeOffset.Parse("2026-01-01T00:00:00.000Z");
            var start   = DateTimeOffset.Parse("2026-10-17T18:00:00.000Z");
            var end     = DateTimeOffset.Parse("2026-10-17T23:00:00.000Z");

            var tariff = new ChargingTariff(
                Id:        ChargingTariff_Id.Parse("DE*GEF*T1"),
                Currency:  Currency.EUR,
                Elements:  [
                    new ChargingTariffElement([
                        new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.50m, 19m, 1m)
                    ]),
                    new ChargingTariffElement(
                        [ new ChargingPriceComponent(ChargingDimensionTypes.TIME, 6.00m, 19m, 60m) ],
                        new ChargingTariffRestrictions(MinDuration: 14400m))
                ],
                Created:    created,
                LastChange: created);

            var offer = new ChargingTariffOffer(
                Id:                          ChargingTariffOffer_Id.Parse("gef-energy-20-off"),
                Name:                        I18NString.Create("20% off energy"),
                Discount:                    new ChargingTariffDiscount(20m, [ ChargingDimensionTypes.ENERGY ]),
                ChargingStationOperatorIds:  [ ChargingStationOperator_Id.Parse("DE*GEF") ],
                Created:                     created,
                LastChange:                  created);

            var ok = ChargingSessionCost.TryCalculate(ChargingSessionCost.FromReadings(start, end, 40m),
                                                      out var cost,
                                                      out var error,
                                                      Tariff:   tariff,
                                                      Offer:    offer,
                                                      TimeZone: "Europe/Berlin");

            Assert.That(ok, Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                // 40 kWh * 0.40 EUR/kWh = 16.00 net + 1h blocking fee (6.00 net) = 22.00 net, 26.18 gross, 4.18 VAT.
                Assert.That(cost!.TotalExcludingVAT, Is.EqualTo(22.00m));
                Assert.That(cost.TotalIncludingVAT,  Is.EqualTo(26.18m));
                Assert.That(cost.TotalVAT,           Is.EqualTo(4.18m));
                Assert.That(cost.Lines.Select(l => $"{l.Source}:{l.Dimension}"), Is.EqualTo(new[] { "tariff:TIME", "offer:ENERGY" }));
            }

        }

        #region D57, D58, D59: what a request may not say

        /// <summary>
        /// A request of half an hour and 10 kWh, its texts replaced as given, read as the hub reads it.
        /// </summary>
        private static JObject Request(params (String Old, String New)[] Replacements)
        {

            var text = """
                       {"periods":[{"endTimestamp":"2026-10-17T10:30:00.000Z","energyKWh":10.000,"mode":"charging","startTimestamp":"2026-10-17T10:00:00.000Z"}],
                        "tariff":{"@id":"DE*GEF*T1","created":"2026-01-01T00:00:00.000Z","currency":"EUR",
                                  "elements":[{"priceComponents":[{"price":0.40,"stepSize":1,"type":"ENERGY","vat":19}]},
                                              {"priceComponents":[{"price":6.00,"stepSize":1,"type":"TIME","vat":19}],"restrictions":{"minDuration":600,"endTime":"23:00"}}],
                                  "lastChange":"2026-01-01T00:00:00.000Z","validFrom":"2026-10-17T00:00:00.000Z","validUntil":"2026-10-18T00:00:00.000Z"}}
                       """;

            foreach (var (old, @new) in Replacements)
            {
                Assert.That(text.Split(old),  Has.Length.EqualTo(2), $"'{old}' once");
                text = text.Replace(old, @new);
            }

            return (JObject) POIJSON.Read(text);

        }

        private static void IsRefused(JObject  Request,
                                      String   Reason)
        {

            Assert.That(ChargingSessionCost.TryCalculate(Request, out var cost, out var error),  Is.False);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(cost,   Is.Null);
                Assert.That(error,  Is.EqualTo(Reason));
            }

        }

        [Test]
        public void The_request_the_refused_ones_differ_from_is_calculated()
        {

            Assert.That(ChargingSessionCost.TryCalculate(Request(), out var cost, out var error),  Is.True, error);

            // 10 kWh * 0.40 EUR/kWh + 20 min * 6.00 EUR/h
            Assert.That(cost!.TotalExcludingVAT,  Is.EqualTo(6.00m));

        }

        // .NET 11 reads 24:00:00 as midnight of the next day. The reasons are those of the vectors tariff-refused-* of WWCPPOIConformanceTests.
        [TestCase("\"endTimestamp\":\"2026-10-17T10:30",   "\"endTimestamp\":\"2026-10-17T24:00",   "The 'endTimestamp' must be a UTC millisecond timestamp ('yyyy-MM-ddTHH:mm:ss.fffZ')!")]
        [TestCase("\"startTimestamp\":\"2026-10-17T10",    "\"startTimestamp\":\"2026-10-16T24",    "The 'startTimestamp' must be a UTC millisecond timestamp ('yyyy-MM-ddTHH:mm:ss.fffZ')!")]
        [TestCase("\"validUntil\":\"2026-10-18T00",        "\"validUntil\":\"2026-10-17T24",        "Invalid end of the validity '2026-10-17T24:00:00.000Z'!")]
        [TestCase("\"created\":\"2026-01-01T00",           "\"created\":\"2025-12-31T24",           "Invalid creation timestamp '2025-12-31T24:00:00.000Z'!")]
        [TestCase("\"endTime\":\"23:00\"",                "\"endTime\":\"24:00\"",                "Invalid endTime '24:00', expected HH:mm!")]
        public void Midnight_is_not_written_as_24_hours(String Old, String New, String Reason)

            => IsRefused(Request((Old, New)), Reason);

        [TestCase("2026-10-17T24:00:00.000Z",    false)]
        [TestCase("2026-10-17 24:00Z",           false)]
        [TestCase("24:00:00 2026-10-17",         false)]
        [TestCase("2026-10-17T24:00:00+02:00",   false)]
        [TestCase("2026-10-17T23:24:24.024Z",    true)]
        [TestCase("2024-10-24T00:24:00.000Z",    true)]
        public void Only_the_hour_is_never_24(String Text, Boolean Taken)

        {

            var tariff = (JObject) Request()["tariff"]!;

            tariff["created"]     = Text;
            tariff["lastChange"]  = "2026-12-01T00:00:00.000Z";

            Assert.That(ChargingTariff.TryParse(tariff, out _, out var error),  Is.EqualTo(Taken), error);

        }

        [TestCase("+0")]
        [TestCase("0")]
        [TestCase("charging, charging")]
        [TestCase("charging ")]
        [TestCase(" charging")]
        [TestCase("Charging")]
        [TestCase("")]
        public void The_mode_of_a_period_is_its_exact_name(String Mode)

            => IsRefused(Request(("\"mode\":\"charging\"", $"\"mode\":\"{Mode}\"")), $"Invalid charging session period mode '{Mode}'!");

        [TestCase("\"energyKWh\":10.000",   "\"energyKWh\":79228162514264337593543950336",       "The 'energyKWh' exceeds Decimal range!")]
        [TestCase("\"energyKWh\":10.000",   "\"energyKWh\":10.000,\"powerW\":79228162514264337593543950336",              "The 'powerW' exceeds Decimal range!")]
        [TestCase("\"minDuration\":600",    "\"minDuration\":7922816251426433759354395033.5",    "Duration restriction '7922816251426433759354395033.5' has sub-100ns precision or exceeds supported range!")]
        [TestCase("\"minDuration\":600",    "\"minDuration\":461168601842.7387904",              "Duration restriction '461168601842.7387904' has sub-100ns precision or exceeds supported range!")]
        [TestCase("\"energyKWh\":10.000",   "\"energyKWh\":79228162514264337593543950335",       "The cost of the charging session exceeds the range it can be calculated in!")]
        [TestCase("\"price\":0.40",         "\"price\":7922816251426433759354395033.5",           "The cost of the charging session exceeds the range it can be calculated in!")]
        public void A_number_beyond_the_range_is_refused_and_does_not_throw(String Old, String New, String Reason)

            => IsRefused(Request((Old, New)), Reason);

        [Test]
        public void The_longest_duration_in_range_is_calculated()

            => Assert.That(ChargingSessionCost.TryCalculate(Request(("\"minDuration\":600", "\"minDuration\":461168601842.7387903")), out _, out var error),  Is.True, error);

        // 10^19 is beyond Int64, but not beyond a decimal.
        [Test]
        public void A_whole_number_beyond_Int64_is_calculated()
        {

            Assert.That(ChargingSessionCost.TryCalculate(Request(("\"energyKWh\":10.000", "\"energyKWh\":10000000000000000000")), out var cost, out var error),  Is.True, error);
            Assert.That(cost!.TotalExcludingVAT,  Is.EqualTo(4000000000000000002.00m));

        }

        [TestCase("9999-12-31T10",  "9999-12-31T10")]
        [TestCase("0001-01-01T10",  "0001-01-01T10")]
        public void The_first_and_the_last_day_do_not_throw(String Start, String End)

            => Assert.That(() => ChargingSessionCost.TryCalculate(Request(("\"startTimestamp\":\"2026-10-17T10", $"\"startTimestamp\":\"{Start}"),
                                                                          ("\"endTimestamp\":\"2026-10-17T10",   $"\"endTimestamp\":\"{End}"),
                                                                          (",\"validFrom\":\"2026-10-17T00:00:00.000Z\",\"validUntil\":\"2026-10-18T00:00:00.000Z\"", "")),
                                                                  out _,
                                                                  out _),
                           Throws.Nothing);

        #endregion

        #region A number beyond Decimal elsewhere

        [Test]
        public void A_number_beyond_the_range_of_an_energy_status_is_refused()
        {

            foreach (var number in new[] { POIJSON.Read("79228162514264337593543950336"), new JValue(1e40) })
            {
                Assert.That(POIEnergyStatus.TryParse(new JObject(new JProperty("used", number), new JProperty("available", 1)), out _, out var error),  Is.False);
                Assert.That(error,  Is.EqualTo("The 'used' of an energy status must be a number, not negative!"));
            }

        }

        [Test]
        public void An_epoch_beyond_the_range_is_refused()
        {

            Assert.That(RoamingNetworkEpoch.TryParse(POIJSON.Read("{\"epoch\":79228162514264337593543950336,\"profiles\":{}}"), out _, out var error),  Is.False);
            Assert.That(error,  Is.EqualTo("An epoch must be { epoch, profiles }, its number from 1 on!"));

        }

        [Test]
        public void EV_Taler_does_not_price_beyond_the_range()
        {

            foreach (var price in new[] { "79228162514264337593543950336", "79228162514264337593543950335" })
            {

                var element = (JObject) POIJSON.Read($"{{\"priceComponents\":[{{\"type\":\"ENERGY\",\"price\":{price},\"vat\":19,\"stepSize\":1}}]}}");

                Assert.That(EVTalerRates.TryOf("EUR", [], [ element ], out _, out var reason),  Is.False);
                Assert.That(reason,  Is.EqualTo("a price component is beyond the range of a decimal"));

            }

        }

        #endregion

    }

}

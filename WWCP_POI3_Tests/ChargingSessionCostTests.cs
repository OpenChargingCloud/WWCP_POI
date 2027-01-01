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

        #region The validity of a tariff is asked of the beginning of the session (D62)

        private static JObject Period(String Start, String End, String Mode = "charging")

            => new (
                   new JProperty("startTimestamp",  $"2026-10-17T{Start}:00.000Z"),
                   new JProperty("endTimestamp",    $"2026-10-17T{End}:00.000Z"),
                   new JProperty("energyKWh",       Mode == "charging" ? 5m : 0m),
                   new JProperty("mode",            Mode)
               );

        private static JObject SessionOf(String ValidFrom, String ValidUntil, params JObject[] Periods)
        {

            var request  = Request(("\"validFrom\":\"2026-10-17T00:00",   $"\"validFrom\":\"{ValidFrom}"),
                                   ("\"validUntil\":\"2026-10-18T00:00",  $"\"validUntil\":\"{ValidUntil}"));

            request["periods"] = new JArray(Periods);

            return request;

        }

        private static void IsPriced(JObject Request, Decimal Total)
        {
            Assert.That(ChargingSessionCost.TryCalculate(Request, out var cost, out var error),  Is.True, error);
            Assert.That(cost!.TotalExcludingVAT,  Is.EqualTo(Total));
        }

        [Test]
        public void A_session_begun_within_the_validity_is_priced_whole()
        {

            // Two periods, the second one beginning after it: 10 kWh * 0.40 EUR/kWh + 20 min * 6.00 EUR/h.
            IsPriced(SessionOf("2026-10-17T10:00", "2026-10-17T10:15", Period("10:00", "10:20"), Period("10:20", "10:30")),  6.00m);

            // Cut at the 10 minutes of its minDuration, after a validity of 5 minutes.
            IsPriced(SessionOf("2026-10-17T10:00", "2026-10-17T10:05", Period("10:00", "10:30")),                            4.00m);

            // Begun by its reservation, over when the charging begins.
            IsPriced(SessionOf("2026-10-17T09:45", "2026-10-17T10:00", Period("09:45", "10:00", "reservation"), Period("10:00", "10:30")),  4.00m);

            // Past the midnight the tariff ends at.
            IsPriced(Request(("\"startTimestamp\":\"2026-10-17T10:00", "\"startTimestamp\":\"2026-10-17T23:50"),
                             ("\"endTimestamp\":\"2026-10-17T10:30",   "\"endTimestamp\":\"2026-10-18T00:10")),              5.00m);

        }

        [Test]
        public void A_session_begun_outside_the_validity_is_refused()
        {

            // At its end, which is exclusive.
            IsRefused(SessionOf("2026-10-17T00:00", "2026-10-17T10:00", Period("10:00", "10:30")),
                      "Period 0: slice at '2026-10-17T10:00:00.000Z' is not before the tariff's validUntil '2026-10-17T10:00:00.000Z'!");

            // Begun by a reservation before it, the charging within it.
            IsRefused(SessionOf("2026-10-17T10:00", "2026-10-18T00:00", Period("09:45", "10:00", "reservation"), Period("10:00", "10:30")),
                      "Period 0: slice at '2026-10-17T09:45:00.000Z' is before the tariff's validFrom '2026-10-17T10:00:00.000Z'!");

        }

        /// <summary>
        /// An offer with a price of its own prices the beginning of the session, the tariff the rest of it, valid by then only.
        /// </summary>
        [Test]
        public void A_tariff_becoming_valid_during_an_offer_does_not_price_the_rest_of_the_session()
        {

            ChargingTariffOffer Until(String NotAfter)

                => new (Id:                          ChargingTariffOffer_Id.Parse("gef-morning"),
                        Name:                        I18NString.Create("Morning"),
                        ChargingTariff:              new ChargingTariffOfferPrice(
                                                         Currency.EUR,
                                                         [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.20m, 19m, 1m) ]) ]
                                                     ),
                        ChargingStationOperatorIds:  [ ChargingStationOperator_Id.Parse("DE*GEF") ],
                        NotAfter:                    DateTimeOffset.Parse($"2026-10-17T{NotAfter}:00.000Z"),
                        Created:                     DateTimeOffset.Parse("2026-01-01T00:00:00.000Z"),
                        LastChange:                  DateTimeOffset.Parse("2026-01-01T00:00:00.000Z"));

            Boolean Calculate(String ValidFrom, String NotAfter, out ChargingSessionCost? Cost, out String? Error)
            {

                var tariff = SessionOf($"2026-10-17T{ValidFrom}", "2026-10-18T00:00")["tariff"]!;

                Assert.That(ChargingTariff.TryParse((JObject) tariff, out var parsed, out var error),  Is.True, error);

                return ChargingSessionCost.TryCalculate(
                           [
                               new ChargingSessionPeriod(DateTimeOffset.Parse("2026-10-17T10:00:00.000Z"), DateTimeOffset.Parse("2026-10-17T10:20:00.000Z"), 5m),
                               new ChargingSessionPeriod(DateTimeOffset.Parse("2026-10-17T10:20:00.000Z"), DateTimeOffset.Parse("2026-10-17T10:30:00.000Z"), 5m)
                           ],
                           out Cost,
                           out Error,
                           Tariff:  parsed,
                           Offer:   Until(NotAfter)
                       );

            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Calculate("10:10", "10:20", out _, out var refused),  Is.False);
                Assert.That(refused,  Is.EqualTo("Period 0: slice at '2026-10-17T10:00:00.000Z' is before the tariff's validFrom '2026-10-17T10:10:00.000Z'!"));

                // Valid from the beginning on: 5 kWh * 0.20 EUR/kWh + 5 kWh * 0.40 EUR/kWh + 10 min * 6.00 EUR/h.
                Assert.That(Calculate("10:00", "10:20", out var cost, out var error),  Is.True, error);
                Assert.That(cost?.TotalExcludingVAT,  Is.EqualTo(4.00m));

                // The offer prices all of it, the validity of the tariff is not asked: 10 kWh * 0.20 EUR/kWh.
                Assert.That(Calculate("10:10", "11:00", out cost, out error),  Is.True, error);
                Assert.That(cost?.TotalExcludingVAT,  Is.EqualTo(2.00m));

            }

        }

        #endregion

        #region Equal limits: power and current hold at that value (O11), duration and energy never (O12)

        /// <summary>
        /// A third element of 1 EUR flat under the given restrictions, beside 20 min * 6.00 EUR/h, or nothing where the period
        /// has no duration: whether it applies to a period without energy, of the given power and current.
        /// </summary>
        [TestCase("\"minPower\":11000,\"maxPower\":11000",     11000,  16,  true)]
        [TestCase("\"minPower\":11000,\"maxPower\":11000",     10999,  16,  false)]
        [TestCase("\"minPower\":11000,\"maxPower\":11000",     11001,  16,  false)]
        [TestCase("\"minPower\":10000,\"maxPower\":11000",     10000,  16,  true)]
        [TestCase("\"minPower\":10000,\"maxPower\":11000",     11000,  16,  false)]
        [TestCase("\"minPower\":0,\"maxPower\":0",             0,      16,  true)]
        [TestCase("\"minCurrent\":16,\"maxCurrent\":16",       11000,  16,  true)]
        [TestCase("\"minCurrent\":16,\"maxCurrent\":16",       11000,  15,  false)]
        [TestCase("\"minCurrent\":10,\"maxCurrent\":16",       11000,  16,  false)]
        [TestCase("\"minCurrent\":0,\"maxCurrent\":0",         11000,  0,   true)]
        [TestCase("\"minEnergy\":0,\"maxEnergy\":0",           11000,  16,  false)]
        [TestCase("\"minEnergy\":0,\"maxEnergy\":1",           11000,  16,  true)]
        [TestCase("\"minDuration\":0,\"maxDuration\":0",       11000,  16,  false)]
        [TestCase("\"minDuration\":0,\"maxDuration\":1",       11000,  16,  true)]
        public void Equal_limits_hold_for_power_and_current_and_never_for_duration_and_energy(String Restrictions, Int32 PowerW, Int32 CurrentA, Boolean Applies)
        {

            foreach (var (end, others) in new[] { ("10:30", 2.00m), ("10:00", 0m) })
                IsPriced(Request(("\"endTimestamp\":\"2026-10-17T10:30",  $"\"endTimestamp\":\"2026-10-17T{end}"),
                                 ("\"energyKWh\":10.000",                 $"\"energyKWh\":0,\"powerW\":{PowerW},\"currentA\":{CurrentA}"),
                                 ("\"endTime\":\"23:00\"}}]",              $"\"endTime\":\"23:00\"}}}},{{\"priceComponents\":[{{\"price\":1.00,\"type\":\"FLAT\"}}],\"restrictions\":{{{Restrictions}}}}}]")),
                         others + (Applies ? 1.00m : 0m));

        }

        #endregion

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

        private const String NoValidity = ",\"validFrom\":\"2026-10-17T00:00:00.000Z\",\"validUntil\":\"2026-10-18T00:00:00.000Z\"";

        // The days before and after them are none a DateTime holds. 10 kWh * 0.40 EUR/kWh + 20 min * 6.00 EUR/h.
        [TestCase("9999-12-31")]
        [TestCase("0001-01-01")]
        public void The_first_and_the_last_day_are_calculated_as_any_other(String Day)
        {

            Assert.That(ChargingSessionCost.TryCalculate(Request(("\"startTimestamp\":\"2026-10-17", $"\"startTimestamp\":\"{Day}"),
                                                                 ("\"endTimestamp\":\"2026-10-17",   $"\"endTimestamp\":\"{Day}"),
                                                                 (NoValidity, "")),
                                                         out var cost,
                                                         out var error),
                        Is.True,
                        error);

            Assert.That(cost!.TotalExcludingVAT,  Is.EqualTo(6.00m));

        }

        // The time zone tells a local time no DateTime holds: from 23:00 UTC of 9999-12-31, a Friday, it is Saturday, 10000-01-01,
        // in Berlin, 30 min * 6.00 EUR/h. In New York it is still Sunday at the beginning of 0001-01-01, 10 min * 6.00 EUR/h.
        [TestCase("Europe/Berlin",     "9999-12-31T22:30", "9999-12-31T23:30",         "\"daysOfWeek\":[\"SATURDAY\"]",    7.00)]
        [TestCase("Europe/Berlin",     "9999-12-31T22:30", "9999-12-31T23:30",         "\"daysOfWeek\":[\"FRIDAY\"]",      4.00)]
        [TestCase("Europe/Berlin",     "9999-12-31T22:30", "9999-12-31T23:30",         "\"startDate\":\"9999-12-31\"",      7.00)]
        [TestCase("Europe/Berlin",     "9999-12-31T22:30", "9999-12-31T23:30",         "\"endDate\":\"9999-12-31\"",        4.00)]
        [TestCase("Europe/Berlin",     "9999-12-31T22:30", "9999-12-31T23:59:59.999Z", "\"startDate\":\"9999-12-31\"",     null)]
        [TestCase("America/New_York",  "0001-01-01T00:00", "0001-01-01T00:20",         "\"daysOfWeek\":[\"SUNDAY\"]",      5.00)]
        [TestCase("America/New_York",  "0001-01-01T00:00", "0001-01-01T00:20",         "\"daysOfWeek\":[\"MONDAY\"]",      4.00)]
        [TestCase("America/New_York",  "0001-01-01T00:00", "0001-01-01T00:20",         "\"startDate\":\"0001-01-01\"",      4.00)]
        [TestCase("America/New_York",  "0001-01-01T00:00", "0001-01-01T00:20",         "\"endDate\":\"0001-01-01\"",        5.00)]
        public void Local_times_beyond_the_first_and_the_last_day_are_calculated(String TimeZone, String Start, String End, String Restriction, Double? Total)
        {

            var request = Request(("\"startTimestamp\":\"2026-10-17T10:00:00.000Z\"", $"\"startTimestamp\":\"{Start}:00.000Z\""),
                                  ("\"endTimestamp\":\"2026-10-17T10:30:00.000Z\"",   $"\"endTimestamp\":\"{(End.EndsWith('Z') ? End : End + ":00.000Z")}\""),
                                  ("\"endTime\":\"23:00\"",                           $"\"endTime\":\"23:00\",{Restriction}"),
                                  (NoValidity,                                        ""));

            request.Add("timeZone", TimeZone);

            Assert.That(ChargingSessionCost.TryCalculate(request, out var cost, out var error),  Is.True, error);

            // 59 min and 59.999 s, billed as begun seconds.
            Assert.That(cost!.TotalExcludingVAT,  Is.EqualTo(Total.HasValue ? (Decimal) Total.Value : 10.00m));

        }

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

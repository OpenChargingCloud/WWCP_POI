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

    }

}

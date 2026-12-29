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

using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What a period of a charging session represents (SPECIFICATION.md, section 14.8).
    /// </summary>
    public enum ChargingSessionPeriodMode
    {
        charging,
        parking,
        reservation,
        reservationExpires
    }


    /// <summary>
    /// One contiguous period of a charging session for deterministic cost calculation (SPECIFICATION.md, section 14.8).
    /// </summary>
    public sealed record ChargingSessionPeriod(DateTimeOffset             StartTimestamp,
                                               DateTimeOffset             EndTimestamp,
                                               Decimal                    EnergyKWh   = 0m,
                                               ChargingSessionPeriodMode  Mode        = ChargingSessionPeriodMode.charging,
                                               Decimal?                   PowerW      = null,
                                               Decimal?                   CurrentA    = null)
    {

        public static class PropertyKeys
        {
            public const String StartTimestamp  = "startTimestamp";
            public const String EndTimestamp    = "endTimestamp";
            public const String EnergyKWh       = "energyKWh";
            public const String Mode            = "mode";
            public const String PowerW          = "powerW";
            public const String CurrentA        = "currentA";
        }

        private static readonly HashSet<String> KnownProperties = new (StringComparer.Ordinal) {
            PropertyKeys.StartTimestamp,
            PropertyKeys.EndTimestamp,
            PropertyKeys.EnergyKWh,
            PropertyKeys.Mode,
            PropertyKeys.PowerW,
            PropertyKeys.CurrentA
        };

        /// <summary>
        /// Try to parse a charging session period from JSON.
        /// </summary>
        public static Boolean TryParse(JObject                                         JSON,
                                       [NotNullWhen(true)]  out ChargingSessionPeriod? Period,
                                       [NotNullWhen(false)] out String?                ErrorResponse)
        {

            Period = null;

            foreach (var property in JSON.Properties())
                if (!KnownProperties.Contains(property.Name))
                {
                    ErrorResponse = $"Unknown charging session period property '{property.Name}'!";
                    return false;
                }

            if (!ChargingSessionCost.TryParseStrictTimestamp(JSON[PropertyKeys.StartTimestamp], PropertyKeys.StartTimestamp, out var startTimestamp, out ErrorResponse) ||
                !ChargingSessionCost.TryParseStrictTimestamp(JSON[PropertyKeys.EndTimestamp],   PropertyKeys.EndTimestamp,   out var endTimestamp,   out ErrorResponse))
            {
                return false;
            }

            var mode = ChargingSessionPeriodMode.charging;

            if (JSON[PropertyKeys.Mode] is JToken modeToken)
            {
                if (modeToken.Type != JTokenType.String ||
                    !POIJSON.TryParseName(modeToken.Value<String>()!, out mode))
                {
                    ErrorResponse = $"Invalid charging session period mode '{modeToken}'!";
                    return false;
                }
            }

            Decimal energyKWh = 0m;
            if (JSON[PropertyKeys.EnergyKWh] is JToken energyToken)
            {
                if (!ChargingSessionCost.TryParseDecimalValue(energyToken, PropertyKeys.EnergyKWh, out energyKWh, out ErrorResponse))
                    return false;
            }

            Decimal? powerW = null;
            if (JSON[PropertyKeys.PowerW] is JToken powerToken)
            {
                if (!ChargingSessionCost.TryParseDecimalValue(powerToken, PropertyKeys.PowerW, out var parsedPower, out ErrorResponse))
                    return false;
                powerW = parsedPower;
            }

            Decimal? currentA = null;
            if (JSON[PropertyKeys.CurrentA] is JToken currentToken)
            {
                if (!ChargingSessionCost.TryParseDecimalValue(currentToken, PropertyKeys.CurrentA, out var parsedCurrent, out ErrorResponse))
                    return false;
                currentA = parsedCurrent;
            }

            Period         = new ChargingSessionPeriod(startTimestamp, endTimestamp, energyKWh, mode, powerW, currentA);
            ErrorResponse  = null;
            return true;

        }

    }


    /// <summary>
    /// One billed component bucket in a deterministic session cost calculation (SPECIFICATION.md, section 14.8).
    /// </summary>
    public sealed record ChargingSessionCostLine(String                  Source,
                                                 Int32                   ElementIndex,
                                                 ChargingDimensionTypes  Dimension,
                                                 Decimal                 RawQuantity,
                                                 Decimal                 BilledQuantity,
                                                 Decimal?                StepSize,
                                                 Decimal                 UnitPrice,
                                                 Decimal?                VATPercent,
                                                 Decimal                 NetAmount,
                                                 Decimal?                GrossAmount);


    /// <summary>
    /// Deterministic charging session cost calculation over effective POI charging tariffs, price statement overrides and
    /// charging tariff offers (SPECIFICATION.md, section 14.8; profile "wwcp-poi-tariff-calculation/v1").
    /// </summary>
    public sealed class ChargingSessionCost
    {

        #region Data

        /// <summary>
        /// Identifier of the deterministic tariff calculation profile (SPECIFICATION.md, section 14.8).
        /// </summary>
        public const String Profile = "wwcp-poi-tariff-calculation/v1";

        private const Int32  MaxPeriods         = 1024;
        private const Int64  TicksPerSecond     = TimeSpan.TicksPerSecond;
        private const Int64  MaxPeriodTicks     = 366L * TimeSpan.TicksPerDay;
        private const Int32  MinutesPerWeek     = 7 * 1440;

        private static readonly HashSet<String> KnownRequestProperties = new (StringComparer.Ordinal) {
            "periods",
            "tariff",
            "priceStatementElements",
            "offer",
            "timeZone"
        };

        #endregion

        #region Properties

        public String                                   Currency                     { get; }
        public Decimal                                  TotalEnergyKWh               { get; }
        public Decimal                                  ChargingDurationSeconds      { get; }
        public Decimal                                  ParkingDurationSeconds       { get; }
        public Decimal                                  ReservationDurationSeconds   { get; }

        public Decimal                                  SubtotalExcludingVAT         { get; }
        public Decimal?                                 SubtotalIncludingVAT         { get; }

        public Boolean                                  MinPriceApplied              { get; }
        public Boolean                                  MaxPriceApplied              { get; }

        public Decimal                                  TotalExcludingVAT            { get; }
        public Decimal?                                 TotalIncludingVAT            { get; }
        public Decimal?                                 TotalVAT                     { get; }

        public ImmutableArray<ChargingSessionCostLine>  Lines                        { get; }

        #endregion

        #region Constructor(s)

        private ChargingSessionCost(String                                   Currency,
                                    Decimal                                  TotalEnergyKWh,
                                    Decimal                                  ChargingDurationSeconds,
                                    Decimal                                  ParkingDurationSeconds,
                                    Decimal                                  ReservationDurationSeconds,
                                    Decimal                                  SubtotalExcludingVAT,
                                    Decimal?                                 SubtotalIncludingVAT,
                                    Boolean                                  MinPriceApplied,
                                    Boolean                                  MaxPriceApplied,
                                    Decimal                                  TotalExcludingVAT,
                                    Decimal?                                 TotalIncludingVAT,
                                    Decimal?                                 TotalVAT,
                                    ImmutableArray<ChargingSessionCostLine>  Lines)
        {
            this.Currency                    = Currency;
            this.TotalEnergyKWh              = TotalEnergyKWh;
            this.ChargingDurationSeconds     = ChargingDurationSeconds;
            this.ParkingDurationSeconds      = ParkingDurationSeconds;
            this.ReservationDurationSeconds  = ReservationDurationSeconds;
            this.SubtotalExcludingVAT        = SubtotalExcludingVAT;
            this.SubtotalIncludingVAT        = SubtotalIncludingVAT;
            this.MinPriceApplied             = MinPriceApplied;
            this.MaxPriceApplied             = MaxPriceApplied;
            this.TotalExcludingVAT           = TotalExcludingVAT;
            this.TotalIncludingVAT           = TotalIncludingVAT;
            this.TotalVAT                    = TotalVAT;
            this.Lines                       = Lines;
        }

        #endregion


        #region (static) FromReadings(StartTimestamp, EndTimestamp, EnergyKWh)

        /// <summary>
        /// Build a single charging period from start and end meter readings (e.g. OCMF start and end).
        /// </summary>
        public static ImmutableArray<ChargingSessionPeriod> FromReadings(DateTimeOffset  StartTimestamp,
                                                                         DateTimeOffset  EndTimestamp,
                                                                         Decimal         EnergyKWh)

            => [ new ChargingSessionPeriod(StartTimestamp, EndTimestamp, EnergyKWh, ChargingSessionPeriodMode.charging) ];

        #endregion

        #region (static) TryCalculate(RequestJSON, out Cost, out ErrorResponse)

        /// <summary>
        /// Try to parse and evaluate a deterministic session cost calculation request from JSON.
        /// </summary>
        public static Boolean TryCalculate(JObject                                      RequestJSON,
                                           [NotNullWhen(true)]  out ChargingSessionCost? Cost,
                                           [NotNullWhen(false)] out String?              ErrorResponse)
        {

            Cost          = null;
            ErrorResponse = null;

            foreach (var property in RequestJSON.Properties())
                if (!KnownRequestProperties.Contains(property.Name))
                {
                    ErrorResponse = $"Unknown tariff calculation request property '{property.Name}'!";
                    return false;
                }

            if (RequestJSON["periods"] is not JArray periodsArray)
            {
                ErrorResponse = "The tariff calculation request needs 'periods' as a JSON array!";
                return false;
            }

            if (periodsArray.Count == 0 || periodsArray.Count > MaxPeriods)
            {
                ErrorResponse = $"The 'periods' array must contain between 1 and {MaxPeriods} entries!";
                return false;
            }

            var periods = new List<ChargingSessionPeriod>(periodsArray.Count);

            foreach (var item in periodsArray)
            {
                if (item is not JObject periodObject ||
                    !ChargingSessionPeriod.TryParse(periodObject, out var period, out ErrorResponse))
                {
                    ErrorResponse ??= "Every entry of 'periods' must be a JSON object!";
                    return false;
                }
                periods.Add(period);
            }

            ChargingTariff? tariff = null;
            if (RequestJSON["tariff"] is JToken tariffToken)
            {
                if (tariffToken is not JObject tariffObject ||
                    !ChargingTariff.TryParse(tariffObject, out tariff, out ErrorResponse))
                {
                    ErrorResponse ??= "The 'tariff' must be a JSON object!";
                    return false;
                }
            }

            List<ChargingTariffElement>? overrideElements = null;
            if (RequestJSON["priceStatementElements"] is JToken elementsToken)
            {
                if (elementsToken is not JArray elementsArray || elementsArray.Count == 0)
                {
                    ErrorResponse = "The 'priceStatementElements' must be a non-empty JSON array!";
                    return false;
                }

                overrideElements = new List<ChargingTariffElement>(elementsArray.Count);

                foreach (var elemItem in elementsArray)
                {
                    if (elemItem is not JObject elemObject ||
                        !ChargingTariffElement.TryParse(elemObject, out var parsedElem, out ErrorResponse))
                    {
                        ErrorResponse ??= "Every entry of 'priceStatementElements' must be a JSON object!";
                        return false;
                    }
                    overrideElements.Add(parsedElem);
                }
            }

            ChargingTariffOffer? offer = null;
            if (RequestJSON["offer"] is JToken offerToken)
            {
                if (offerToken is not JObject offerObject ||
                    !ChargingTariffOffer.TryParse(offerObject, out offer, out ErrorResponse))
                {
                    ErrorResponse ??= "The 'offer' must be a JSON object!";
                    return false;
                }
            }

            String? timeZone = null;
            if (RequestJSON["timeZone"] is JToken zoneToken)
            {
                if (zoneToken.Type != JTokenType.String)
                {
                    ErrorResponse = "The 'timeZone' must be a JSON string!";
                    return false;
                }
                timeZone = zoneToken.Value<String>();
            }

            return TryCalculate(periods, out Cost, out ErrorResponse, tariff, overrideElements, offer, timeZone);

        }

        #endregion

        #region (static) TryCalculate(Periods, out Cost, out ErrorResponse, Tariff = null, PriceStatementElements = null, Offer = null, TimeZone = null)

        /// <summary>
        /// Deterministically calculate the cost of a charging session (SPECIFICATION.md, section 14.8).
        /// </summary>
        public static Boolean TryCalculate(IEnumerable<ChargingSessionPeriod>   Periods,
                                           [NotNullWhen(true)]  out ChargingSessionCost?  Cost,
                                           [NotNullWhen(false)] out String?               ErrorResponse,
                                           ChargingTariff?                      Tariff                   = null,
                                           IEnumerable<ChargingTariffElement>?  PriceStatementElements   = null,
                                           ChargingTariffOffer?                 Offer                    = null,
                                           String?                              TimeZone                 = null)
        {

            try
            {
                return TryCalculateInRange(Periods, out Cost, out ErrorResponse, Tariff, PriceStatementElements, Offer, TimeZone);
            }

            // Each number is in range, but not what is calculated of them, e.g. the Wh of its kWh, or the day after the last one.
            catch (Exception e) when (e is OverflowException or ArgumentOutOfRangeException)
            {
                Cost           = null;
                ErrorResponse  = "The cost of the charging session exceeds the range it can be calculated in!";
                return false;
            }

        }

        private static Boolean TryCalculateInRange(IEnumerable<ChargingSessionPeriod>             Periods,
                                                   [NotNullWhen(true)]  out ChargingSessionCost?  Cost,
                                                   [NotNullWhen(false)] out String?               ErrorResponse,
                                                   ChargingTariff?                                Tariff,
                                                   IEnumerable<ChargingTariffElement>?            PriceStatementElements,
                                                   ChargingTariffOffer?                           Offer,
                                                   String?                                        TimeZone)
        {

            Cost          = null;
            ErrorResponse = null;

            #region 1. Validate periods, time zone, tariff and offer

            var periods = (Periods ?? []).ToArray();

            if (periods.Length == 0 || periods.Length > MaxPeriods)
            {
                ErrorResponse = $"The 'periods' list must contain between 1 and {MaxPeriods} entries!";
                return false;
            }

            TimeZoneInfo timeZoneInfo = TimeZoneInfo.Utc;

            if (TimeZone is not null)
            {
                var trimmedZone = TimeZone.Trim();
                if (trimmedZone.Length == 0 ||
                    !Time_Zone.TryParse(trimmedZone, out var parsedZone) ||
                    !POITimeZones.TryFind(parsedZone, out var resolvedZone))
                {
                    ErrorResponse = $"The time zone '{(trimmedZone.Length == 0 ? TimeZone : trimmedZone)}' is no time zone of a region of the IANA time zone database this reader knows!";
                    return false;
                }
                timeZoneInfo = resolvedZone;
            }

            // Validate period ordering, contiguity and non-negative quantities.
            for (var i = 0; i < periods.Length; i++)
            {
                var p = periods[i];

                if (p.EndTimestamp < p.StartTimestamp)
                {
                    ErrorResponse = $"Period {i}: endTimestamp must not be before startTimestamp!";
                    return false;
                }

                if ((p.EndTimestamp - p.StartTimestamp).Ticks > MaxPeriodTicks)
                {
                    ErrorResponse = $"Period {i}: duration must not exceed 366 days!";
                    return false;
                }

                if (p.EnergyKWh < 0m)
                {
                    ErrorResponse = $"Period {i}: energyKWh must not be negative!";
                    return false;
                }

                if (p.Mode != ChargingSessionPeriodMode.charging && p.EnergyKWh > 0m)
                {
                    ErrorResponse = $"Period {i}: energyKWh must be 0 when mode is '{p.Mode}'!";
                    return false;
                }

                if (p.PowerW < 0m)
                {
                    ErrorResponse = $"Period {i}: powerW must not be negative!";
                    return false;
                }

                if (p.CurrentA < 0m)
                {
                    ErrorResponse = $"Period {i}: currentA must not be negative!";
                    return false;
                }
            }

            if (periods.Any(p => p.Mode == ChargingSessionPeriodMode.reservationExpires))
            {
                if (periods.Length != 1)
                {
                    ErrorResponse = "A session with mode 'reservationExpires' must consist of a single period!";
                    return false;
                }
            }
            else
            {
                var seenChargingOrParking = false;

                for (var i = 0; i < periods.Length; i++)
                {
                    var p = periods[i];

                    if (p.Mode == ChargingSessionPeriodMode.reservation)
                    {
                        if (seenChargingOrParking)
                        {
                            ErrorResponse = $"Period {i}: a 'reservation' period must not follow charging or parking periods!";
                            return false;
                        }

                        if (i > 0 && periods[i - 1].EndTimestamp != p.StartTimestamp)
                        {
                            ErrorResponse = $"Period {i}: contiguous reservation periods must match endTimestamp to next startTimestamp!";
                            return false;
                        }
                    }
                    else
                    {
                        if (!seenChargingOrParking)
                        {
                            if (i > 0 && periods[i - 1].EndTimestamp > p.StartTimestamp)
                            {
                                ErrorResponse = $"Period {i}: reservation endTimestamp must not exceed the startTimestamp of charging!";
                                return false;
                            }
                            seenChargingOrParking = true;
                        }
                        else if (periods[i - 1].EndTimestamp != p.StartTimestamp)
                        {
                            ErrorResponse = $"Period {i}: contiguous charging and parking periods must match endTimestamp to next startTimestamp!";
                            return false;
                        }
                    }
                }
            }

            // Validate tariff, priceStatementElements and offer.
            var statementElements = PriceStatementElements?.ToArray();

            if (statementElements is not null)
            {
                if (Tariff is null)
                {
                    ErrorResponse = "Price statement elements require a base 'tariff'!";
                    return false;
                }

                if (statementElements.Length == 0)
                {
                    ErrorResponse = "The 'priceStatementElements' must not be empty!";
                    return false;
                }
            }

            if (Tariff is not null && !Tariff.IsComplete && (Tariff.Currency is null || statementElements is null))
            {
                ErrorResponse = "An effective charging tariff must have a currency and at least one element!";
                return false;
            }

            if (Tariff is null && Offer?.ChargingTariff is null)
            {
                ErrorResponse = "At least one of a complete 'tariff' or an 'offer' with its own 'chargingTariff' is required!";
                return false;
            }

            if (Offer?.Discount is not null && Tariff is null)
            {
                ErrorResponse = "An offer carrying a 'discount' requires a base 'tariff'!";
                return false;
            }

            var currency = Tariff?.Currency?.ISOCode ?? Offer!.ChargingTariff!.Currency.ISOCode;

            if (Tariff is not null && Offer?.ChargingTariff is not null &&
                !String.Equals(Tariff.Currency!.ISOCode, Offer.ChargingTariff.Currency.ISOCode, StringComparison.Ordinal))
            {
                ErrorResponse = $"The currency '{Offer.ChargingTariff.Currency.ISOCode}' of the offer's chargingTariff does not match the currency '{Tariff.Currency!.ISOCode}' of the base tariff!";
                return false;
            }

            var baseElements  = Tariff is not null
                                    ? (statementElements is not null ? [ .. statementElements ] : Tariff.Elements)
                                    : ImmutableArray<ChargingTariffElement>.Empty;

            var offerElements = Offer?.ChargingTariff is not null
                                    ? Offer.ChargingTariff.Elements
                                    : ImmutableArray<ChargingTariffElement>.Empty;

            // Validate that minDuration / maxDuration on all elements have exact 100 ns tick representation (at most 7 fractional digits).
            foreach (var elem in baseElements.Concat(offerElements))
            {
                if (elem.Restrictions is { } r)
                {
                    if (!TrySecondsToTicks(r.MinDuration, out _, out ErrorResponse) ||
                        !TrySecondsToTicks(r.MaxDuration, out _, out ErrorResponse))
                    {
                        return false;
                    }
                }
            }

            #endregion

            #region 2. Session start, slicing helpers and bucket state

            var firstNonReservation = periods.FirstOrDefault(p => p.Mode != ChargingSessionPeriodMode.reservation);
            var sessionStartTicks   = (firstNonReservation ?? periods[0]).StartTimestamp.UtcTicks;

            var buckets             = new Dictionary<(String Source, Int32 ElementIndex, ChargingDimensionTypes Dimension), BucketAccumulator>();
            var offerAppliedAll     = Offer is not null;

            Decimal totalEnergyKWh              = 0m;
            Decimal chargingDurationSeconds     = 0m;
            Decimal parkingDurationSeconds      = 0m;
            Decimal reservationDurationSeconds  = 0m;
            Decimal cumulativeEnergyWh          = 0m;

            Boolean OfferAppliesOnSlice(Int64 SliceStartTicks, Boolean PositiveDuration)
            {
                if (Offer is null)
                    return false;

                var startInstant = new DateTimeOffset(SliceStartTicks, TimeSpan.Zero);

                if (PositiveDuration)
                {
                    if (Offer.NotBefore.HasValue && startInstant < Offer.NotBefore.Value)
                        return false;
                    if (Offer.NotAfter.HasValue && startInstant >= Offer.NotAfter.Value)
                        return false;
                    return Offer.IsOpenAt(startInstant, timeZoneInfo);
                }

                return Offer.AppliesAt(startInstant, timeZoneInfo);
            }

            ImmutableArray<ChargingTariffElement>? discountedBaseElements = null;

            if (Offer?.Discount is { } discount && !baseElements.IsEmpty)
            {
                discountedBaseElements = [ .. baseElements.Select(element =>
                    new ChargingTariffElement(
                        element.PriceComponents.Select(comp =>
                            discount.Reduces(comp.Type)
                                ? new ChargingPriceComponent(comp.Type, comp.Price * (100m - discount.Percent) / 100m, comp.VAT, comp.StepSize)
                                : comp),
                        element.Restrictions)) ];
            }

            #endregion

            #region 3. Slice and evaluate each period

            for (var pIndex = 0; pIndex < periods.Length; pIndex++)
            {

                var period       = periods[pIndex];
                var pStartTicks  = period.StartTimestamp.UtcTicks;
                var pEndTicks    = period.EndTimestamp.  UtcTicks;
                var positiveDur  = pEndTicks > pStartTicks;
                var periodWh     = period.EnergyKWh * 1000m;

                totalEnergyKWh += period.EnergyKWh;

                var periodSeconds = (Decimal) (pEndTicks - pStartTicks) / TicksPerSecond;

                switch (period.Mode)
                {
                    case ChargingSessionPeriodMode.charging:     chargingDurationSeconds    += periodSeconds; break;
                    case ChargingSessionPeriodMode.parking:      parkingDurationSeconds     += periodSeconds; break;
                    case ChargingSessionPeriodMode.reservation:  reservationDurationSeconds += periodSeconds; break;
                }

                // 3a. Collect deterministic UTC time cut-points inside (pStartTicks, pEndTicks).
                var timeCuts = new SortedSet<Int64> { pStartTicks, pEndTicks };

                if (positiveDur)
                {
                    void AddCut(Int64 candidateTicks)
                    {
                        if (candidateTicks > pStartTicks && candidateTicks < pEndTicks)
                            timeCuts.Add(candidateTicks);
                    }

                    if (Offer is not null)
                    {
                        if (Offer.NotBefore.HasValue) AddCut(Offer.NotBefore.Value.UtcTicks);
                        if (Offer.NotAfter. HasValue) AddCut(Offer.NotAfter. Value.UtcTicks);

                        if (Offer.OpeningTimes is { } openingTimes)
                        {
                            foreach (var ex in openingTimes.ExceptionalOpenings.Concat(openingTimes.ExceptionalClosings))
                            {
                                AddCut(ex.Begin.UtcTicks);
                                AddCut(ex.End.  UtcTicks);
                            }

                            if (!openingTimes.IsOpen24Hours)
                            {
                                var week = RegularWeekOf(openingTimes);
                                AddLocalMinuteBoundaries(pStartTicks, pEndTicks, timeZoneInfo, week, AddCut);
                            }
                        }
                    }

                    // Local day midnights + restriction startTime/endTime + sessionStart + minDuration/maxDuration.
                    var localMinutesToCut = new SortedSet<Int32> { 0 };

                    foreach (var elem in baseElements.Concat(offerElements))
                    {
                        if (elem.Restrictions is not { } r)
                            continue;

                        if (TrySecondsToTicks(r.MinDuration, out var minDurTicks, out _) && minDurTicks.HasValue)
                            AddCut(sessionStartTicks + minDurTicks.Value);

                        if (TrySecondsToTicks(r.MaxDuration, out var maxDurTicks, out _) && maxDurTicks.HasValue)
                            AddCut(sessionStartTicks + maxDurTicks.Value);

                        if (r.StartTime.HasValue)
                            localMinutesToCut.Add(r.StartTime.Value.Hour * 60 + r.StartTime.Value.Minute);

                        if (r.EndTime.HasValue)
                            localMinutesToCut.Add(r.EndTime.Value.Hour * 60 + r.EndTime.Value.Minute);
                    }

                    AddLocalClockCuts(pStartTicks, pEndTicks, timeZoneInfo, localMinutesToCut, AddCut);
                }

                var timePoints = timeCuts.ToArray();
                var sliceCount = positiveDur ? timePoints.Length - 1 : 1;

                // 3b. Collect deterministic energy bands [e_m, e_{m+1}) inside [cumulativeEnergyWh, cumulativeEnergyWh + periodWh).
                var e0         = cumulativeEnergyWh;
                var e1         = cumulativeEnergyWh + periodWh;
                var energyCuts = new SortedSet<Decimal> { e0 };

                if (periodWh > 0m)
                {
                    energyCuts.Add(e1);
                    foreach (var elem in baseElements.Concat(offerElements))
                    {
                        if (elem.Restrictions is not { } r)
                            continue;
                        if (r.MinEnergy.HasValue && r.MinEnergy.Value > e0 && r.MinEnergy.Value < e1)
                            energyCuts.Add(r.MinEnergy.Value);
                        if (r.MaxEnergy.HasValue && r.MaxEnergy.Value > e0 && r.MaxEnergy.Value < e1)
                            energyCuts.Add(r.MaxEnergy.Value);
                    }
                }

                var energyPoints = energyCuts.ToArray();
                var bandCount    = periodWh > 0m ? energyPoints.Length - 1 : 1;

                // 3c. Evaluate the K × M grid of (timeSlice k, energyBand m) and enforce metrological separability.
                var grid = new CellSelection[sliceCount, bandCount];

                for (var k = 0; k < sliceCount; k++)
                {

                    var sStartTicks = timePoints[k];
                    var sEndTicks   = positiveDur ? timePoints[k + 1] : pStartTicks;
                    var offerActive = OfferAppliesOnSlice(sStartTicks, positiveDur);

                    if (!offerActive)
                        offerAppliedAll = false;

                    var usesBaseTariff = !offerActive || Offer!.Discount is not null;

                    if (usesBaseTariff)
                    {
                        if (Tariff is null)
                        {
                            ErrorResponse = $"Period {pIndex}: the offer '{Offer!.Id}' does not apply throughout the session and no base tariff was given!";
                            return false;
                        }

                        var startInstant = new DateTimeOffset(sStartTicks, TimeSpan.Zero);

                        if (Tariff.ValidFrom.HasValue && startInstant < Tariff.ValidFrom.Value)
                        {
                            ErrorResponse = $"Period {pIndex}: slice at '{startInstant:yyyy-MM-ddTHH:mm:ss.fffZ}' is before the tariff's validFrom '{Tariff.ValidFrom.Value:yyyy-MM-ddTHH:mm:ss.fffZ}'!";
                            return false;
                        }

                        if (Tariff.ValidUntil.HasValue && startInstant >= Tariff.ValidUntil.Value)
                        {
                            ErrorResponse = $"Period {pIndex}: slice at '{startInstant:yyyy-MM-ddTHH:mm:ss.fffZ}' is not before the tariff's validUntil '{Tariff.ValidUntil.Value:yyyy-MM-ddTHH:mm:ss.fffZ}'!";
                            return false;
                        }
                    }

                    Func<ChargingDimensionTypes, String> sourceOf = dim =>
                        offerActive && (Offer!.ChargingTariff is not null || Offer.Discount?.Reduces(dim) == true)
                            ? "offer"
                            : "tariff";
                    var activeElements = offerActive && Offer!.ChargingTariff is not null
                                             ? offerElements
                                             : offerActive && discountedBaseElements.HasValue
                                                   ? discountedBaseElements.Value
                                                   : baseElements;

                    // Verify required instantaneous measurements (powerW / currentA) on candidate elements for this mode.
                    foreach (var elem in activeElements)
                    {
                        if (!MatchesReservationMode(elem.Restrictions, period.Mode))
                            continue;

                        if (elem.Restrictions is { } r)
                        {
                            if ((r.MinPower.HasValue || r.MaxPower.HasValue) && !period.PowerW.HasValue)
                            {
                                ErrorResponse = $"Period {pIndex}: missing 'powerW' required to evaluate power restrictions!";
                                return false;
                            }

                            if ((r.MinCurrent.HasValue || r.MaxCurrent.HasValue) && !period.CurrentA.HasValue)
                            {
                                ErrorResponse = $"Period {pIndex}: missing 'currentA' required to evaluate current restrictions!";
                                return false;
                            }
                        }
                    }

                    for (var m = 0; m < bandCount; m++)
                    {
                        var sampleEnergyWh = energyPoints[m];
                        if (!TrySelectComponents(sourceOf, activeElements, sStartTicks, positiveDur, sessionStartTicks, sampleEnergyWh, periodWh > 0m, period, timeZoneInfo, pIndex, out var cell, out ErrorResponse))
                            return false;
                        grid[k, m] = cell;
                    }

                }

                // Enforce K × M separability when periodWh > 0.
                if (periodWh > 0m)
                {
                    if (sliceCount > 1)
                    {
                        for (var m = 0; m < bandCount; m++)
                        {
                            var firstEnergy = grid[0, m].EnergyKey;
                            for (var k = 1; k < sliceCount; k++)
                                if (grid[k, m].EnergyKey != firstEnergy)
                                {
                                    ErrorResponse = $"Period {pIndex}: ambiguous energy distribution across a time or offer boundary; an intermediate meter reading is required!";
                                    return false;
                                }
                        }
                    }

                    if (bandCount > 1)
                    {
                        for (var k = 0; k < sliceCount; k++)
                        {
                            var first = grid[k, 0];
                            for (var m = 1; m < bandCount; m++)
                            {
                                var other = grid[k, m];
                                if (other.FlatKey       != first.FlatKey       ||
                                    other.TimeKey       != first.TimeKey       ||
                                    other.ParkingKey    != first.ParkingKey    ||
                                    other.MaxCurrentKey != first.MaxCurrentKey ||
                                    other.MinCurrentKey != first.MinCurrentKey)
                                {
                                    ErrorResponse = $"Period {pIndex}: ambiguous time distribution across an energy threshold; an intermediate meter reading is required!";
                                    return false;
                                }
                            }
                        }
                    }
                }

                // 3d. Accumulate quantities into component buckets.
                if (periodWh > 0m)
                {
                    for (var m = 0; m < bandCount; m++)
                    {
                        var bandWh = energyPoints[m + 1] - energyPoints[m];
                        if (grid[0, m].Energy is { } energyComp)
                            GetBucket(buckets, energyComp).RawQuantity += bandWh;
                    }
                }

                for (var k = 0; k < sliceCount; k++)
                {
                    var sStartTicks = timePoints[k];
                    var sEndTicks   = positiveDur ? timePoints[k + 1] : pStartTicks;
                    var sliceSec    = (Decimal) (sEndTicks - sStartTicks) / TicksPerSecond;
                    var cell        = grid[k, 0];

                    if (cell.Flat is { } flatComp)
                        GetBucket(buckets, flatComp).RawQuantity = 1m;

                    if (positiveDur && sliceSec > 0m)
                    {
                        if ((period.Mode == ChargingSessionPeriodMode.charging || period.Mode == ChargingSessionPeriodMode.reservation) && cell.Time is { } timeComp)
                            GetBucket(buckets, timeComp).RawQuantity += sliceSec;

                        if (period.Mode == ChargingSessionPeriodMode.parking && cell.Parking is { } parkingComp)
                            GetBucket(buckets, parkingComp).RawQuantity += sliceSec;
                    }

                    if (period.Mode == ChargingSessionPeriodMode.charging && period.CurrentA is > 0m)
                    {
                        if (cell.MaxCurrent is { } maxCurrComp)
                        {
                            var b = GetBucket(buckets, maxCurrComp);
                            if (!b.HasSample || period.CurrentA.Value > b.RawQuantity)
                            {
                                b.RawQuantity = period.CurrentA.Value;
                                b.HasSample   = true;
                            }
                        }

                        if (cell.MinCurrent is { } minCurrComp)
                        {
                            var b = GetBucket(buckets, minCurrComp);
                            if (!b.HasSample || period.CurrentA.Value < b.RawQuantity)
                            {
                                b.RawQuantity = period.CurrentA.Value;
                                b.HasSample   = true;
                            }
                        }
                    }
                }

                cumulativeEnergyWh = e1;

            }

            #endregion

            #region 4. Quantize buckets, apply session price limits and round to currency minor unit

            var lines = new List<ChargingSessionCostLine>();

            foreach (var bucket in buckets.Values
                         .OrderBy(b => b.Source == "tariff" ? 0 : 1)
                         .ThenBy(b => b.ElementIndex)
                         .ThenBy(b => b.Component.Type.ToString(), StringComparer.Ordinal))
            {
                if (bucket.Component.Type != ChargingDimensionTypes.FLAT && bucket.RawQuantity <= 0m)
                    continue;

                var billed = bucket.Component.Type == ChargingDimensionTypes.FLAT
                                 ? 1m
                                 : Billed(bucket.RawQuantity, bucket.Component.StepSize!.Value);

                var divisor = bucket.Component.Type switch {
                                  ChargingDimensionTypes.ENERGY        => 1000m,
                                  ChargingDimensionTypes.TIME          => 3600m,
                                  ChargingDimensionTypes.PARKING_TIME  => 3600m,
                                  _                                    => 1m
                              };

                var unitPrice   = bucket.Component.Price;
                var vatPercent  = bucket.Component.VAT;
                var netAmount   = unitPrice * billed / divisor;
                var grossAmount = vatPercent.HasValue
                                      ? (unitPrice * (100m + vatPercent.Value) / 100m) * billed / divisor
                                      : (Decimal?) null;

                lines.Add(new ChargingSessionCostLine(bucket.Source,
                                                      bucket.ElementIndex,
                                                      bucket.Component.Type,
                                                      bucket.RawQuantity,
                                                      billed,
                                                      bucket.Component.StepSize,
                                                      unitPrice,
                                                      vatPercent,
                                                      netAmount,
                                                      grossAmount));
            }

            var subtotalNet      = lines.Aggregate(0m, (sum, line) => sum + line.NetAmount);
            var allLinesHaveVAT  = lines.All(line => line.GrossAmount.HasValue);
            var subtotalGross    = allLinesHaveVAT
                                       ? lines.Aggregate(0m, (sum, line) => sum + line.GrossAmount!.Value)
                                       : (Decimal?) null;

            // Resolve effective session minPrice / maxPrice.
            ChargingPriceLimit? effectiveMinPrice = Tariff?.MinPrice;
            ChargingPriceLimit? effectiveMaxPrice = Tariff?.MaxPrice;

            if (offerAppliedAll && Offer is not null)
            {
                if (Offer.ChargingTariff is not null)
                {
                    effectiveMinPrice = Offer.ChargingTariff.MinPrice;
                    effectiveMaxPrice = Offer.ChargingTariff.MaxPrice;
                }
                else if (Offer.Discount is { Dimensions.IsEmpty: true } wholeDiscount)
                {
                    effectiveMinPrice = ScaleLimit(effectiveMinPrice, wholeDiscount.Percent);
                    effectiveMaxPrice = ScaleLimit(effectiveMaxPrice, wholeDiscount.Percent);
                }
            }

            var minTriggeredNet   = effectiveMinPrice is not null && subtotalNet < effectiveMinPrice.ExcludingVAT;
            var maxTriggeredNet   = !minTriggeredNet && effectiveMaxPrice is not null && subtotalNet > effectiveMaxPrice.ExcludingVAT;
            var clampedNet        = minTriggeredNet
                                        ? effectiveMinPrice!.ExcludingVAT
                                        : maxTriggeredNet
                                              ? effectiveMaxPrice!.ExcludingVAT
                                              : subtotalNet;

            var minTriggeredGross = false;
            var maxTriggeredGross = false;
            var clampedGross      = subtotalGross;

            if (clampedGross.HasValue)
            {
                if (effectiveMinPrice is not null)
                {
                    if (effectiveMinPrice.IncludingVAT.HasValue)
                    {
                        if (clampedGross.Value < effectiveMinPrice.IncludingVAT.Value)
                        {
                            clampedGross      = effectiveMinPrice.IncludingVAT.Value;
                            minTriggeredGross = true;
                        }
                    }
                    else if (minTriggeredNet)
                    {
                        clampedGross = null;
                    }
                }

                if (clampedGross.HasValue && effectiveMaxPrice is not null)
                {
                    if (effectiveMaxPrice.IncludingVAT.HasValue)
                    {
                        if (clampedGross.Value > effectiveMaxPrice.IncludingVAT.Value)
                        {
                            clampedGross      = effectiveMaxPrice.IncludingVAT.Value;
                            maxTriggeredGross = true;
                        }
                    }
                    else if (maxTriggeredNet)
                    {
                        clampedGross = null;
                    }
                }
            }

            var totalExcludingVAT = EVTalerAmounts.Round(clampedNet, currency);
            var totalIncludingVAT = clampedGross.HasValue ? EVTalerAmounts.Round(clampedGross.Value, currency) : (Decimal?) null;
            var totalVAT          = totalIncludingVAT.HasValue ? totalIncludingVAT.Value - totalExcludingVAT : (Decimal?) null;

            Cost = new ChargingSessionCost(currency,
                                           totalEnergyKWh,
                                           chargingDurationSeconds,
                                           parkingDurationSeconds,
                                           reservationDurationSeconds,
                                           subtotalNet,
                                           subtotalGross,
                                           minTriggeredNet || minTriggeredGross,
                                           maxTriggeredNet || maxTriggeredGross,
                                           totalExcludingVAT,
                                           totalIncludingVAT,
                                           totalVAT,
                                           [ .. lines ]);

            ErrorResponse = null;
            return true;

            #endregion

        }

        #endregion


        #region (internal) Parsing & Slicing Helpers

        private sealed record SelectedComponent(String                 Source,
                                                Int32                  ElementIndex,
                                                ChargingPriceComponent Component)
        {
            public (String, Int32, ChargingDimensionTypes) Key => (Source, ElementIndex, Component.Type);
        }

        private readonly record struct CellSelection(SelectedComponent? Flat,
                                                     SelectedComponent? Energy,
                                                     SelectedComponent? Time,
                                                     SelectedComponent? Parking,
                                                     SelectedComponent? MaxCurrent,
                                                     SelectedComponent? MinCurrent)
        {
            public (String, Int32, ChargingDimensionTypes)? FlatKey       => Flat?.      Key;
            public (String, Int32, ChargingDimensionTypes)? EnergyKey     => Energy?.    Key;
            public (String, Int32, ChargingDimensionTypes)? TimeKey       => Time?.      Key;
            public (String, Int32, ChargingDimensionTypes)? ParkingKey    => Parking?.   Key;
            public (String, Int32, ChargingDimensionTypes)? MaxCurrentKey => MaxCurrent?.Key;
            public (String, Int32, ChargingDimensionTypes)? MinCurrentKey => MinCurrent?.Key;
        }

        private sealed class BucketAccumulator(String                 Source,
                                               Int32                  ElementIndex,
                                               ChargingPriceComponent Component,
                                               Int32                  Order)
        {
            public String                 Source        { get; } = Source;
            public Int32                  ElementIndex  { get; } = ElementIndex;
            public ChargingPriceComponent Component     { get; } = Component;
            public Int32                  Order         { get; } = Order;
            public Decimal                RawQuantity   { get; set; }
            public Boolean                HasSample     { get; set; }
        }

        private static BucketAccumulator GetBucket(Dictionary<(String, Int32, ChargingDimensionTypes), BucketAccumulator> Buckets,
                                                   SelectedComponent                                                      Selected)
        {
            if (!Buckets.TryGetValue(Selected.Key, out var bucket))
                Buckets[Selected.Key] = bucket = new BucketAccumulator(Selected.Source, Selected.ElementIndex, Selected.Component, Buckets.Count);
            return bucket;
        }

        private static Decimal Billed(Decimal Quantity, Decimal Step)
            => Math.Ceiling(Quantity / Step) * Step;

        private static ChargingPriceLimit? ScaleLimit(ChargingPriceLimit? Limit, Decimal DiscountPercent)
            => Limit is null
                   ? null
                   : new ChargingPriceLimit(Limit.ExcludingVAT * (100m - DiscountPercent) / 100m,
                                            Limit.IncludingVAT.HasValue
                                                ? Limit.IncludingVAT.Value * (100m - DiscountPercent) / 100m
                                                : null);

        private static Boolean MatchesReservationMode(ChargingTariffRestrictions? Restrictions,
                                                      ChargingSessionPeriodMode   Mode)
            => Mode switch {
                   ChargingSessionPeriodMode.reservation         => Restrictions?.Reservation == ChargingReservationRestriction.RESERVATION,
                   ChargingSessionPeriodMode.reservationExpires  => Restrictions?.Reservation == ChargingReservationRestriction.RESERVATION_EXPIRES,
                   _                                             => Restrictions?.Reservation is null
               };

        private static Boolean TrySelectComponents(Func<ChargingDimensionTypes, String>    SourceOf,
                                                   ImmutableArray<ChargingTariffElement>   Elements,
                                                   Int64                                   SliceStartTicks,
                                                   Boolean                                 PositiveDuration,
                                                   Int64                                   SessionStartTicks,
                                                   Decimal                                 SampleEnergyWh,
                                                   Boolean                                 PositiveEnergy,
                                                   ChargingSessionPeriod                   Period,
                                                   TimeZoneInfo                            TimeZone,
                                                   Int32                                   PeriodIndex,
                                                   out CellSelection                       Selection,
                                                   [NotNullWhen(false)] out String?        ErrorResponse)
        {

            Selection     = default;
            ErrorResponse = null;

            var startInstant   = new DateTimeOffset(SliceStartTicks, TimeSpan.Zero);
            var localInstant   = TimeZoneInfo.ConvertTime(startInstant, TimeZone);
            var localDate      = DateOnly.FromDateTime(localInstant.DateTime);
            var localTime      = new TimeOnly(localInstant.Hour, localInstant.Minute);
            var localDayOfWeek = localInstant.DayOfWeek;
            var prevDayOfWeek  = localInstant.DateTime.Date.AddDays(-1).DayOfWeek;
            var elapsedSeconds = (Decimal) (SliceStartTicks - SessionStartTicks) / TicksPerSecond;

            SelectedComponent? flat = null, energy = null, time = null, parking = null, maxCurrent = null, minCurrent = null;

            for (var eIndex = 0; eIndex < Elements.Length; eIndex++)
            {
                var elem = Elements[eIndex];

                if (!RestrictionsHold(elem.Restrictions,
                                      Period.Mode,
                                      localDate,
                                      localTime,
                                      localDayOfWeek,
                                      prevDayOfWeek,
                                      elapsedSeconds,
                                      PositiveDuration,
                                      SampleEnergyWh,
                                      PositiveEnergy,
                                      Period.PowerW,
                                      Period.CurrentA))
                {
                    continue;
                }

                foreach (var comp in elem.PriceComponents)
                {
                    var source = SourceOf(comp.Type);
                    switch (comp.Type)
                    {
                        case ChargingDimensionTypes.FLAT:
                            flat ??= new SelectedComponent(source, eIndex, comp);
                            break;

                        case ChargingDimensionTypes.ENERGY when Period.Mode == ChargingSessionPeriodMode.charging:
                            energy ??= new SelectedComponent(source, eIndex, comp);
                            break;

                        case ChargingDimensionTypes.TIME when Period.Mode is ChargingSessionPeriodMode.charging or ChargingSessionPeriodMode.reservation:
                            time ??= new SelectedComponent(source, eIndex, comp);
                            break;

                        case ChargingDimensionTypes.PARKING_TIME when Period.Mode == ChargingSessionPeriodMode.parking:
                            parking ??= new SelectedComponent(source, eIndex, comp);
                            break;

                        case ChargingDimensionTypes.MAX_CURRENT when Period.Mode == ChargingSessionPeriodMode.charging:
                            if (!Period.CurrentA.HasValue)
                            {
                                ErrorResponse = $"Period {PeriodIndex}: missing 'currentA' required to bill a MAX_CURRENT price component!";
                                return false;
                            }
                            maxCurrent ??= new SelectedComponent(source, eIndex, comp);
                            break;

                        case ChargingDimensionTypes.MIN_CURRENT when Period.Mode == ChargingSessionPeriodMode.charging:
                            if (!Period.CurrentA.HasValue)
                            {
                                ErrorResponse = $"Period {PeriodIndex}: missing 'currentA' required to bill a MIN_CURRENT price component!";
                                return false;
                            }
                            minCurrent ??= new SelectedComponent(source, eIndex, comp);
                            break;
                    }
                }
            }

            Selection = new CellSelection(flat, energy, time, parking, maxCurrent, minCurrent);
            return true;

        }

        private static Boolean RestrictionsHold(ChargingTariffRestrictions?  R,
                                                ChargingSessionPeriodMode    Mode,
                                                DateOnly                     LocalDate,
                                                TimeOnly                     LocalTime,
                                                DayOfWeek                    LocalDayOfWeek,
                                                DayOfWeek                    PrevDayOfWeek,
                                                Decimal                      ElapsedSeconds,
                                                Boolean                      PositiveDuration,
                                                Decimal                      SampleEnergyWh,
                                                Boolean                      PositiveEnergy,
                                                Decimal?                     PowerW,
                                                Decimal?                     CurrentA)
        {

            if (!MatchesReservationMode(R, Mode))
                return false;

            if (R is null)
                return true;

            if (R.StartDate.HasValue && LocalDate < R.StartDate.Value)
                return false;

            if (R.EndDate.HasValue && LocalDate >= R.EndDate.Value)
                return false;

            if (R.StartTime.HasValue && R.EndTime.HasValue && R.EndTime.Value < R.StartTime.Value)
            {
                // Overnight window (e.g. 22:00-06:00): [startTime, 24:00) on DaysOfWeek, or [00:00, endTime) on day after DaysOfWeek.
                var inEvening = LocalTime >= R.StartTime.Value && (R.DaysOfWeek.IsEmpty || R.DaysOfWeek.Contains(LocalDayOfWeek));
                var inMorning = LocalTime <  R.EndTime.  Value && (R.DaysOfWeek.IsEmpty || R.DaysOfWeek.Contains(PrevDayOfWeek));
                if (!inEvening && !inMorning)
                    return false;
            }
            else
            {
                if (R.StartTime.HasValue && LocalTime < R.StartTime.Value)
                    return false;

                if (R.EndTime.HasValue && LocalTime >= R.EndTime.Value)
                    return false;

                if (!R.DaysOfWeek.IsEmpty && !R.DaysOfWeek.Contains(LocalDayOfWeek))
                    return false;
            }

            if (R.MinDuration.HasValue && ElapsedSeconds < R.MinDuration.Value)
                return false;

            if (R.MaxDuration.HasValue &&
                !(ElapsedSeconds < R.MaxDuration.Value ||
                  (!PositiveDuration && R.MinDuration == 0m && R.MaxDuration.Value == 0m && ElapsedSeconds == 0m)))
            {
                return false;
            }

            if (R.MinEnergy.HasValue && SampleEnergyWh < R.MinEnergy.Value)
                return false;

            if (R.MaxEnergy.HasValue &&
                !(SampleEnergyWh < R.MaxEnergy.Value ||
                  (!PositiveEnergy && R.MinEnergy == 0m && R.MaxEnergy.Value == 0m && SampleEnergyWh == 0m)))
            {
                return false;
            }

            if (R.MinPower.HasValue && PowerW!.Value < R.MinPower.Value)
                return false;

            if (R.MaxPower.HasValue &&
                !(PowerW!.Value < R.MaxPower.Value || (R.MinPower == R.MaxPower && PowerW.Value == R.MaxPower.Value)))
            {
                return false;
            }

            if (R.MinCurrent.HasValue && CurrentA!.Value < R.MinCurrent.Value)
                return false;

            if (R.MaxCurrent.HasValue &&
                !(CurrentA!.Value < R.MaxCurrent.Value || (R.MinCurrent == R.MaxCurrent && CurrentA.Value == R.MaxCurrent.Value)))
            {
                return false;
            }

            return true;

        }

        private static BitArray RegularWeekOf(ImmutableOpeningTimes OpeningTimes)
        {
            var week = new BitArray(MinutesPerWeek);
            foreach (var (dayOfWeek, periods) in OpeningTimes.RegularOpenings)
            {
                var day = ((Int32) dayOfWeek + 6) % 7;
                foreach (var period in periods)
                {
                    var begin = day * 1440 + period.PeriodBegin.Hour * 60 + period.PeriodBegin.Minute;
                    var end   = day * 1440 + period.PeriodEnd.  Hour * 60 + period.PeriodEnd.  Minute;
                    if (end <= begin)
                        end += 1440;
                    for (var minute = begin; minute < end; minute++)
                        week[minute % MinutesPerWeek] = true;
                }
            }
            return week;
        }

        private static void AddLocalMinuteBoundaries(Int64          StartTicks,
                                                     Int64          EndTicks,
                                                     TimeZoneInfo   TimeZone,
                                                     BitArray       Week,
                                                     Action<Int64>  AddCut)
        {
            var day     = TimeZoneInfo.ConvertTime(new DateTimeOffset(StartTicks, TimeSpan.Zero), TimeZone).Date.AddDays(-1);
            var lastDay = TimeZoneInfo.ConvertTime(new DateTimeOffset(EndTicks,   TimeSpan.Zero), TimeZone).Date.AddDays(1);

            for (; day <= lastDay; day = day.AddDays(1))
            {
                var offset = ((Int32) day.DayOfWeek + 6) % 7 * 1440;
                for (var minute = 0; minute < 1440; minute++)
                {
                    if (!Week[offset + minute])
                        continue;

                    var first = minute;
                    while (minute < 1440 && Week[offset + minute])
                        minute++;

                    AddLocalDateTimeCuts(day.AddMinutes(first),  TimeZone, AddCut);
                    AddLocalDateTimeCuts(day.AddMinutes(minute), TimeZone, AddCut);
                }
            }
        }

        private static void AddLocalClockCuts(Int64             StartTicks,
                                              Int64             EndTicks,
                                              TimeZoneInfo      TimeZone,
                                              IEnumerable<Int32> MinutesOfDay,
                                              Action<Int64>     AddCut)
        {
            var day     = TimeZoneInfo.ConvertTime(new DateTimeOffset(StartTicks, TimeSpan.Zero), TimeZone).Date.AddDays(-1);
            var lastDay = TimeZoneInfo.ConvertTime(new DateTimeOffset(EndTicks,   TimeSpan.Zero), TimeZone).Date.AddDays(1);
            var minutes = MinutesOfDay.ToArray();

            for (; day <= lastDay; day = day.AddDays(1))
                foreach (var minute in minutes)
                    AddLocalDateTimeCuts(day.AddMinutes(minute), TimeZone, AddCut);

            AddOffsetTransitionCuts(StartTicks, EndTicks, TimeZone, AddCut);
        }

        private static void AddOffsetTransitionCuts(Int64         StartTicks,
                                                    Int64         EndTicks,
                                                    TimeZoneInfo  TimeZone,
                                                    Action<Int64> AddCut)
        {
            if (TimeZone == TimeZoneInfo.Utc || EndTicks <= StartTicks)
                return;

            var startSec = StartTicks / TicksPerSecond;
            var endSec   = (EndTicks + TicksPerSecond - 1) / TicksPerSecond;
            const Int64 stepSec = 900;

            var prevSec    = startSec;
            var prevOffset = TimeZone.GetUtcOffset(new DateTimeOffset(prevSec * TicksPerSecond, TimeSpan.Zero));

            for (var curSec = prevSec + stepSec; ; curSec += stepSec)
            {
                if (curSec > endSec)
                    curSec = endSec;

                var curOffset = TimeZone.GetUtcOffset(new DateTimeOffset(curSec * TicksPerSecond, TimeSpan.Zero));

                if (curOffset != prevOffset)
                {
                    var lo = prevSec;
                    var hi = curSec;
                    while (hi - lo > 1)
                    {
                        var mid = lo + (hi - lo) / 2;
                        if (TimeZone.GetUtcOffset(new DateTimeOffset(mid * TicksPerSecond, TimeSpan.Zero)) == prevOffset)
                            lo = mid;
                        else
                            hi = mid;
                    }
                    AddCut(hi * TicksPerSecond);
                }

                if (curSec >= endSec)
                    break;

                prevSec    = curSec;
                prevOffset = curOffset;
            }
        }

        private static void AddLocalDateTimeCuts(DateTime      Local,
                                                 TimeZoneInfo  TimeZone,
                                                 Action<Int64> AddCut)
        {

            Local = DateTime.SpecifyKind(Local, DateTimeKind.Unspecified);

            if (TimeZone == TimeZoneInfo.Utc)
            {
                AddCut(new DateTimeOffset(Local, TimeSpan.Zero).UtcTicks);
                return;
            }

            if (TimeZone.IsInvalidTime(Local))
            {
                var jumped = Local;
                while (TimeZone.IsInvalidTime(jumped))
                    jumped = jumped.AddMinutes(1);
                AddCut(new DateTimeOffset(jumped, TimeZone.GetUtcOffset(jumped)).UtcTicks);
                return;
            }

            if (TimeZone.IsAmbiguousTime(Local))
            {
                foreach (var offset in TimeZone.GetAmbiguousTimeOffsets(Local))
                    AddCut(new DateTimeOffset(Local, offset).UtcTicks);
                return;
            }

            AddCut(new DateTimeOffset(Local, TimeZone.GetUtcOffset(Local)).UtcTicks);

        }

        internal static Boolean TrySecondsToTicks(Decimal?                          Seconds,
                                                  out Int64?                        Ticks,
                                                  [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Ticks         = null;
            ErrorResponse = null;

            if (!Seconds.HasValue)
                return true;

            // Compared before it is multiplied: a decimal holds seconds whose ticks it does not.
            if (Decimal.Abs(Seconds.Value) > (Decimal) (Int64.MaxValue / 2) / TicksPerSecond ||
                Seconds.Value * TicksPerSecond is var scaled && Decimal.Truncate(scaled) != scaled)
            {
                ErrorResponse = $"Duration restriction '{POIJSON.NumberText(Seconds.Value)}' has sub-100ns precision or exceeds supported range!";
                return false;
            }

            Ticks = (Int64) (Seconds.Value * TicksPerSecond);
            return true;

        }

        internal static Boolean TryParseStrictTimestamp(JToken?                           Token,
                                                        String                            PropertyName,
                                                        out DateTimeOffset                Timestamp,
                                                        [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Timestamp = default;

            var text = Token?.Type == JTokenType.String ? Token.Value<String>() : null;

            if (text is null ||
                text.Length != 24 ||
                !DateTimeOffset.TryParseExact(text,
                                              "yyyy-MM-ddTHH:mm:ss.fffZ",
                                              CultureInfo.InvariantCulture,
                                              DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                              out Timestamp) ||
                Timestamp.ToISO8601() != text)   // .NET 11 reads 24:00:00 as midnight of the next day.
            {
                ErrorResponse = $"The '{PropertyName}' must be a UTC millisecond timestamp ('yyyy-MM-ddTHH:mm:ss.fffZ')!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        internal static Boolean TryParseDecimalValue(JToken                            Token,
                                                     String                            PropertyName,
                                                     out Decimal                       Value,
                                                     [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = 0m;

            if (Token is not JValue { Type: JTokenType.Integer or JTokenType.Float } jValue)
            {
                ErrorResponse = $"The '{PropertyName}' must be a number!";
                return false;
            }

            // A whole number beyond Int64 is read as a BigInteger, and a decimal holds it up to 96 bits.
            if (jValue.Value is BigInteger whole && BigInteger.Abs(whole) <= new BigInteger(Decimal.MaxValue))
                Value = (Decimal) whole;

            else if (!jValue.TryAsDecimal(out Value))
            {
                ErrorResponse = $"The '{PropertyName}' exceeds Decimal range!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

    }

}

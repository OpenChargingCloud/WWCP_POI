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

using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The admin status of a charging tariff offer changed.
    /// </summary>
    public delegate Task OnChargingTariffOfferAdminStatusChangedDelegate(DateTimeOffset                                    Timestamp,
                                                                         EventTracking_Id                                  EventTrackingId,
                                                                         ChargingTariffOffer                               ChargingTariffOffer,
                                                                         Timestamped<ChargingTariffOfferAdminStatusType>   OldStatus,
                                                                         Timestamped<ChargingTariffOfferAdminStatusType>   NewStatus,
                                                                         Context?                                          DataSource);

    /// <summary>
    /// The status of a charging tariff offer changed.
    /// </summary>
    public delegate Task OnChargingTariffOfferStatusChangedDelegate(DateTimeOffset                               Timestamp,
                                                                    EventTracking_Id                             EventTrackingId,
                                                                    ChargingTariffOffer                          ChargingTariffOffer,
                                                                    Timestamped<ChargingTariffOfferStatusType>   OldStatus,
                                                                    Timestamped<ChargingTariffOfferStatusType>   NewStatus,
                                                                    Context?                                     DataSource);


    /// <summary>
    /// The sessions a charging tariff offer of a charging station operator is for.
    /// </summary>
    public enum ChargingTariffOfferSessions
    {

        /// <summary>
        /// Sessions paid without a contract.
        /// </summary>
        adHoc,

        /// <summary>
        /// Sessions with a contract of an e-mobility provider.
        /// </summary>
        contract

    }


    /// <summary>
    /// A charging tariff offer: another price for a time at the EVSEs of groups or of operators, of a charging station
    /// operator at its own EVSEs, or of an e-mobility provider for its customers at the EVSEs of any operator. It changes
    /// neither the groups nor the EVSEs; no effective member takes it.
    /// </summary>
    /// <remarks>
    /// - What: exactly one of a price of its own and a discount.
    /// - Where: at least one of EVSE groups, charging station groups, charging pool groups and operators: an EVSE is covered
    ///   where it, its charging station or its charging pool is a member of one of the groups, or where its operator is named.
    /// - When: from notBefore until notAfter, both inclusive, as of keys, and within its opening times.
    /// - For which sessions: how often one contract takes it; of an operator's offer also ad hoc or with a contract, and of
    ///   the contracts of which providers.
    /// Its status is calculated: planned before its notBefore, active, expired after its notAfter, unless its owner sets it
    /// exhausted before.
    /// </remarks>
    public sealed class ChargingTariffOffer : AImmutableEMobilityEntity<ChargingTariffOffer_Id,
                                                                        ChargingTariffOfferAdminStatusType,
                                                                        ChargingTariffOfferStatusType>,
                                              IEquatable<ChargingTariffOffer>,
                                              IComparable<ChargingTariffOffer>
    {

        #region Data

        /// <summary>
        /// The minutes of a week.
        /// </summary>
        private const Int32 MinutesPerWeek = 7 * 24 * 60;

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/chargingTariffOffer/v1";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of its price of its own.
            /// </summary>
            public const String  ChargingTariff               = "chargingTariff";

            /// <summary>
            /// The property of its discount.
            /// </summary>
            public const String  Discount                     = "discount";

            /// <summary>
            /// The property of the identifications of the EVSE groups it covers.
            /// </summary>
            public const String  EVSEGroupIds                 = "EVSEGroupIds";

            /// <summary>
            /// The property of the identifications of the charging station groups it covers.
            /// </summary>
            public const String  ChargingStationGroupIds      = "chargingStationGroupIds";

            /// <summary>
            /// The property of the identifications of the charging pool groups it covers.
            /// </summary>
            public const String  ChargingPoolGroupIds         = "chargingPoolGroupIds";

            /// <summary>
            /// The property of the identifications of the charging station operators it covers.
            /// </summary>
            public const String  ChargingStationOperatorIds   = "chargingStationOperatorIds";

            /// <summary>
            /// The property of its notBefore.
            /// </summary>
            public const String  NotBefore                    = "notBefore";

            /// <summary>
            /// The property of its notAfter.
            /// </summary>
            public const String  NotAfter                     = "notAfter";

            /// <summary>
            /// The property of its opening times.
            /// </summary>
            public const String  OpeningTimes                 = "openingTimes";

            /// <summary>
            /// The property of the sessions it is for.
            /// </summary>
            public const String  Sessions                     = "sessions";

            /// <summary>
            /// The property of the identifications of the e-mobility providers with whose contracts it is for.
            /// </summary>
            public const String  EMobilityProviderIds         = "eMobilityProviderIds";

            /// <summary>
            /// The property of its maximum of sessions per contract.
            /// </summary>
            public const String  MaxSessionsPerContract       = "maxSessionsPerContract";

        }

        #endregion


        /// <summary>
        /// Its price of its own, unless it gives a discount.
        /// </summary>
        public ChargingTariffOfferPrice?                  ChargingTariff                { get; }

        /// <summary>
        /// Its discount, unless it has a price of its own.
        /// </summary>
        public ChargingTariffDiscount?                    Discount                      { get; }

        /// <summary>
        /// The EVSE groups whose EVSEs it covers, in the order of their identifications.
        /// </summary>
        public ImmutableArray<EVSEGroup_Id>               EVSEGroupIds                  { get; }

        /// <summary>
        /// The charging station groups whose charging stations' EVSEs it covers, in the order of their identifications.
        /// </summary>
        public ImmutableArray<ChargingStationGroup_Id>    ChargingStationGroupIds       { get; }

        /// <summary>
        /// The charging pool groups whose charging pools' EVSEs it covers, in the order of their identifications.
        /// </summary>
        public ImmutableArray<ChargingPoolGroup_Id>       ChargingPoolGroupIds          { get; }

        /// <summary>
        /// The charging station operators all of whose EVSEs it covers, in the order of their identifications.
        /// </summary>
        public ImmutableArray<ChargingStationOperator_Id> ChargingStationOperatorIds    { get; }

        /// <summary>
        /// From when it applies, inclusive; null: always since.
        /// </summary>
        public DateTimeOffset?                            NotBefore                     { get; }

        /// <summary>
        /// Until when it applies, inclusive; null: for good.
        /// </summary>
        public DateTimeOffset?                            NotAfter                      { get; }

        /// <summary>
        /// When it applies within its validity, as a charging pool writes its opening times; null: at any time.
        /// </summary>
        public ImmutableOpeningTimes?                     OpeningTimes                  { get; }

        /// <summary>
        /// Of an offer of a charging station operator: the sessions it is for; null: ad hoc and with a contract.
        /// </summary>
        public ChargingTariffOfferSessions?               Sessions                      { get; }

        /// <summary>
        /// Of an offer of a charging station operator: the e-mobility providers with whose contracts it is for, in the
        /// order of their identifications; none: the contracts of every provider.
        /// </summary>
        public ImmutableArray<EMobilityProvider_Id>       EMobilityProviderIds          { get; }

        /// <summary>
        /// How often one contract, or ad hoc one means of payment, takes it, at least once; null: every time.
        /// </summary>
        public UInt32?                                    MaxSessionsPerContract        { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new charging tariff offer.
        /// </summary>
        /// <exception cref="ArgumentException">Neither or both of a price and a discount, nothing it covers, a notAfter before
        /// its notBefore, a maximum of sessions of 0, or an identification given twice.</exception>
        public ChargingTariffOffer(ChargingTariffOffer_Id                             Id,
                                   I18NString?                                        Name                         = null,
                                   I18NString?                                        Description                  = null,
                                   ChargingTariffOfferPrice?                          ChargingTariff               = null,
                                   ChargingTariffDiscount?                            Discount                     = null,
                                   IEnumerable<EVSEGroup_Id>?                         EVSEGroupIds                 = null,
                                   IEnumerable<ChargingStationGroup_Id>?              ChargingStationGroupIds      = null,
                                   IEnumerable<ChargingPoolGroup_Id>?                 ChargingPoolGroupIds         = null,
                                   IEnumerable<ChargingStationOperator_Id>?           ChargingStationOperatorIds   = null,
                                   DateTimeOffset?                                    NotBefore                    = null,
                                   DateTimeOffset?                                    NotAfter                     = null,
                                   ImmutableOpeningTimes?                             OpeningTimes                 = null,
                                   ChargingTariffOfferSessions?                       Sessions                     = null,
                                   IEnumerable<EMobilityProvider_Id>?                 EMobilityProviderIds         = null,
                                   UInt32?                                            MaxSessionsPerContract       = null,

                                   Timestamped<ChargingTariffOfferAdminStatusType>?   InitialAdminStatus           = null,
                                   Timestamped<ChargingTariffOfferStatusType>?        InitialStatus                = null,
                                   UInt16?                                            MaxAdminStatusScheduleSize   = null,
                                   UInt16?                                            MaxStatusScheduleSize        = null,

                                   String?                                            DataSource                   = null,
                                   DateTimeOffset?                                    Created                      = null,
                                   DateTimeOffset?                                    LastChange                   = null,

                                   CustomDataNew?                                     CustomData                   = null,
                                   UserDefinedDictionary?                             InternalData                 = null)

            : base(Id,
                   Name,
                   Description,

                   // Since its creation, unless told otherwise: active, whenever its times tell so (StatusAt).
                   InitialAdminStatus         ?? new Timestamped<ChargingTariffOfferAdminStatusType>(Created ?? Timestamp.Now, ChargingTariffOfferAdminStatusType.Operational),
                   InitialStatus              ?? new Timestamped<ChargingTariffOfferStatusType>     (Created ?? Timestamp.Now, ChargingTariffOfferStatusType.Active),
                   MaxAdminStatusScheduleSize ?? DefaultMaxAdminStatusScheduleSize,
                   MaxStatusScheduleSize      ?? DefaultMaxStatusScheduleSize,

                   DataSource,
                   Created,
                   LastChange,

                   CustomData,
                   InternalData)

        {

            if ((ChargingTariff is null) == (Discount is null))
                throw new ArgumentException($"The charging tariff offer '{Id}' must have exactly one of a price of its own and a discount!", nameof(ChargingTariff));

            this.ChargingTariff              = ChargingTariff;
            this.Discount                    = Discount;
            this.EVSEGroupIds                = POIJSON.OrderedIds(EVSEGroupIds,               $"EVSE group of the charging tariff offer '{Id}'");
            this.ChargingStationGroupIds     = POIJSON.OrderedIds(ChargingStationGroupIds,    $"charging station group of the charging tariff offer '{Id}'");
            this.ChargingPoolGroupIds        = POIJSON.OrderedIds(ChargingPoolGroupIds,       $"charging pool group of the charging tariff offer '{Id}'");
            this.ChargingStationOperatorIds  = POIJSON.OrderedIds(ChargingStationOperatorIds, $"charging station operator of the charging tariff offer '{Id}'");
            this.NotBefore                   = NotBefore;
            this.NotAfter                    = NotAfter;
            this.OpeningTimes                = OpeningTimes;
            this.Sessions                    = Sessions;
            this.EMobilityProviderIds        = POIJSON.OrderedIds(EMobilityProviderIds,       $"e-mobility provider of the charging tariff offer '{Id}'");
            this.MaxSessionsPerContract      = MaxSessionsPerContract;

            if (this.EVSEGroupIds.IsEmpty && this.ChargingStationGroupIds.IsEmpty && this.ChargingPoolGroupIds.IsEmpty && this.ChargingStationOperatorIds.IsEmpty)
                throw new ArgumentException($"The charging tariff offer '{Id}' must name at least one EVSE group, charging station group, charging pool group or charging station operator!", nameof(EVSEGroupIds));

            if (NotBefore.HasValue && NotAfter.HasValue && NotAfter.Value < NotBefore.Value)
                throw new ArgumentException($"The {PropertyKeys.NotAfter} of the charging tariff offer '{Id}' must not be before its {PropertyKeys.NotBefore}!", nameof(NotAfter));

            if (MaxSessionsPerContract == 0)
                throw new ArgumentException($"The maximum of sessions per contract of the charging tariff offer '{Id}' must be at least 1!", nameof(MaxSessionsPerContract));

        }

        #endregion


        #region Status events

        private readonly Lock                                              statusEventsLock  = new ();
        private          OnChargingTariffOfferAdminStatusChangedDelegate?  onAdminStatusChanged;
        private          OnChargingTariffOfferStatusChangedDelegate?       onStatusChanged;

        /// <summary>
        /// An event fired whenever the admin status changed.
        /// </summary>
        public event OnChargingTariffOfferAdminStatusChangedDelegate? OnAdminStatusChanged
        {
            add    { lock (statusEventsLock) { onAdminStatusChanged += value; ListenToAdminStatus(onAdminStatusChanged is not null); } }
            remove { lock (statusEventsLock) { onAdminStatusChanged -= value; ListenToAdminStatus(onAdminStatusChanged is not null); } }
        }

        /// <summary>
        /// An event fired whenever the status set for it changed.
        /// </summary>
        public event OnChargingTariffOfferStatusChangedDelegate? OnStatusChanged
        {
            add    { lock (statusEventsLock) { onStatusChanged += value; ListenToStatus(onStatusChanged is not null); } }
            remove { lock (statusEventsLock) { onStatusChanged -= value; ListenToStatus(onStatusChanged is not null); } }
        }

        /// <inheritdoc/>
        protected override async Task OnAdminStatusScheduleChanged(DateTimeOffset                                    Timestamp,
                                                                   EventTracking_Id                                  EventTrackingId,
                                                                   Timestamped<ChargingTariffOfferAdminStatusType>   NewStatus,
                                                                   Timestamped<ChargingTariffOfferAdminStatusType>   OldStatus,
                                                                   Context?                                          DataSource)
        {
            var onAdminStatusChanged = this.onAdminStatusChanged;
            if (onAdminStatusChanged is not null)
                await onAdminStatusChanged(Timestamp, EventTrackingId, this, OldStatus, NewStatus, DataSource);
        }

        /// <inheritdoc/>
        protected override async Task OnStatusScheduleChanged(DateTimeOffset                               Timestamp,
                                                              EventTracking_Id                             EventTrackingId,
                                                              Timestamped<ChargingTariffOfferStatusType>   NewStatus,
                                                              Timestamped<ChargingTariffOfferStatusType>   OldStatus,
                                                              Context?                                     DataSource)
        {
            var onStatusChanged = this.onStatusChanged;
            if (onStatusChanged is not null)
                await onStatusChanged(Timestamp, EventTrackingId, this, OldStatus, NewStatus, DataSource);
        }

        #endregion


        #region IsValidAt(Timestamp)

        /// <summary>
        /// Whether the given time is within its notBefore and notAfter, both inclusive.
        /// </summary>
        public Boolean IsValidAt(DateTimeOffset Timestamp)

            => (!NotBefore.HasValue || Timestamp >= NotBefore.Value) &&
               (!NotAfter. HasValue || Timestamp <= NotAfter. Value);

        #endregion

        #region StatusAt(Timestamp)

        /// <summary>
        /// Its status at the given time: exhausted, when its owner set it so; else planned before its notBefore, expired
        /// after its notAfter, and active in between.
        /// </summary>
        public ChargingTariffOfferStatusType StatusAt(DateTimeOffset Timestamp)
        {

            if (CurrentStatus is Timestamped<ChargingTariffOfferStatusType> set &&
                set.Value     == ChargingTariffOfferStatusType.Exhausted &&
                set.Timestamp <= Timestamp)
            {
                return ChargingTariffOfferStatusType.Exhausted;
            }

            return NotBefore.HasValue && Timestamp < NotBefore.Value ? ChargingTariffOfferStatusType.Planned
                 : NotAfter. HasValue && Timestamp > NotAfter. Value ? ChargingTariffOfferStatusType.Expired
                 : ChargingTariffOfferStatusType.Active;

        }

        #endregion

        #region StatusSince(Timestamp)

        /// <summary>
        /// Its status at the given time, see StatusAt(…), with the time it has it since: the time its owner set it
        /// exhausted, its creation while planned, its notBefore (or creation) while active, its notAfter once expired.
        /// </summary>
        public Timestamped<ChargingTariffOfferStatusType> StatusSince(DateTimeOffset Timestamp)
        {

            var status = StatusAt(Timestamp);

            var since  = status == ChargingTariffOfferStatusType.Exhausted ? CurrentStatus!.Value.Timestamp
                       : status == ChargingTariffOfferStatusType.Planned   ? Created
                       : status == ChargingTariffOfferStatusType.Expired   ? NotAfter!.Value
                       : NotBefore ?? Created;

            return new Timestamped<ChargingTariffOfferStatusType>(since, status);

        }

        #endregion

        #region IsActive

        /// <summary>
        /// Whether it is active now, see StatusAt(…).
        /// </summary>
        public Boolean IsActive
            => StatusAt(Timestamp.Now) == ChargingTariffOfferStatusType.Active;

        #endregion

        #region NextStatusChange(Timestamp)

        /// <summary>
        /// When its status, as its times tell it, changes next after the given time: at its notBefore while it is
        /// planned, right after its notAfter while it is active; null when it does not any more.
        /// </summary>
        public DateTimeOffset? NextStatusChange(DateTimeOffset Timestamp)

            => NotBefore.HasValue && Timestamp <  NotBefore.Value ? NotBefore.Value
             : NotAfter. HasValue && Timestamp <= NotAfter. Value ? After(NotAfter)
             : null;

        #endregion

        #region IsOpenAt(Timestamp, TimeZone = null)

        /// <summary>
        /// Whether its opening times are open at the given time, at an EVSE in the given time zone, UTC when none is given:
        /// not during an exceptional closing, but during an exceptional opening, else by its regular openings in local
        /// time. Without opening times at any time.
        /// </summary>
        /// <param name="Timestamp">A time.</param>
        /// <param name="TimeZone">The time zone of the charging pool of the EVSE, see SPECIFICATION 9.4.</param>
        public Boolean IsOpenAt(DateTimeOffset  Timestamp,
                                TimeZoneInfo?   TimeZone   = null)
        {

            var openness = OpenIn(OpeningTimes, Timestamp);

            if (openness != Openness.Regularly)
                return openness == Openness.Open;

            var local = LocalTicks.At(Timestamp.UtcTicks, TimeZone ?? TimeZoneInfo.Utc);
            var day   = LocalTicks.DayOf(local);

            return RegularWeekOf(OpeningTimes!)[((Int32) LocalTicks.DayOfWeek(day) + 6) % 7 * 1440 +
                                                (Int32) ((local - day * TimeSpan.TicksPerDay) / TimeSpan.TicksPerMinute)];

        }

        #endregion

        #region AppliesAt(Timestamp, TimeZone = null)

        /// <summary>
        /// Whether it applies at the given time at an EVSE it covers, in the given time zone: it is active then, and its
        /// opening times are open.
        /// </summary>
        /// <param name="Timestamp">A time.</param>
        /// <param name="TimeZone">The time zone of the charging pool of the EVSE, UTC when none is given.</param>
        public Boolean AppliesAt(DateTimeOffset  Timestamp,
                                 TimeZoneInfo?   TimeZone   = null)

            => StatusAt(Timestamp) == ChargingTariffOfferStatusType.Active &&
               IsOpenAt(Timestamp, TimeZone);

        #endregion

        #region Covers(EVSE, ChargingStation, ChargingPool)

        /// <summary>
        /// Whether it covers the given EVSE of the given charging station and charging pool: where it, its charging station
        /// or its charging pool is a member of one of the groups it names, or where its operator is named. The groups are
        /// looked up by the given function: a group that does not exist (any more) is left out.
        /// </summary>
        public Boolean Covers(EVSE_Id                                     EVSEId,
                              ChargingStation_Id                          ChargingStationId,
                              ChargingPool_Id                             ChargingPoolId,
                              Func<EVSEGroup_Id,            EVSEGroup?>             EVSEGroupOf,
                              Func<ChargingStationGroup_Id, ChargingStationGroup?>  ChargingStationGroupOf,
                              Func<ChargingPoolGroup_Id,    ChargingPoolGroup?>     ChargingPoolGroupOf)

            => ChargingStationOperatorIds.Contains(EVSEId.OperatorId) ||
               EVSEGroupIds.           Any(groupId => EVSEGroupOf           (groupId)?.EVSEIds.           Contains(EVSEId)            == true) ||
               ChargingStationGroupIds.Any(groupId => ChargingStationGroupOf(groupId)?.ChargingStationIds.Contains(ChargingStationId) == true) ||
               ChargingPoolGroupIds.   Any(groupId => ChargingPoolGroupOf   (groupId)?.ChargingPoolIds.   Contains(ChargingPoolId)    == true);

        #endregion

        #region (static) SessionsOverlap(Offer1, Offer2)

        /// <summary>
        /// Whether the given offers apply to some of the same sessions: both to ad hoc sessions, or both to sessions with
        /// a contract of a provider both name, or one of them names none.
        /// </summary>
        public static Boolean SessionsOverlap(ChargingTariffOffer  Offer1,
                                              ChargingTariffOffer  Offer2)
        {

            var adHoc1     = Offer1.Sessions is null or ChargingTariffOfferSessions.adHoc;
            var adHoc2     = Offer2.Sessions is null or ChargingTariffOfferSessions.adHoc;
            var contract1  = Offer1.Sessions is null or ChargingTariffOfferSessions.contract;
            var contract2  = Offer2.Sessions is null or ChargingTariffOfferSessions.contract;

            if (adHoc1 && adHoc2)
                return true;

            return contract1 && contract2 &&
                   (Offer1.EMobilityProviderIds.IsEmpty ||
                    Offer2.EMobilityProviderIds.IsEmpty ||
                    Offer1.EMobilityProviderIds.Intersect(Offer2.EMobilityProviderIds).Any());

        }

        #endregion

        #region (static) TimesOverlap(Offer1, Offer2, TimeZone = null)

        /// <summary>
        /// Whether the given offers apply at some of the same times at an EVSE in the given time zone, UTC when none is
        /// given: some time within both their notBefore and notAfter, both inclusive, at which both their opening times
        /// are open. Regular openings are local times of the time zone, exceptional openings and closings periods of
        /// absolute time: an exceptional closing closes, else an exceptional opening opens, else the regular openings
        /// apply. The boundaries of the exceptional periods split the common times into stretches; a stretch of more than
        /// a week, also one without an end, is compared week by week, a shorter one day by day.
        /// </summary>
        /// <param name="Offer1">A charging tariff offer.</param>
        /// <param name="Offer2">Another charging tariff offer.</param>
        /// <param name="TimeZone">The time zone of the charging pool of the EVSE, see SPECIFICATION 9.4.</param>
        public static Boolean TimesOverlap(ChargingTariffOffer  Offer1,
                                           ChargingTariffOffer  Offer2,
                                           TimeZoneInfo?        TimeZone   = null)
        {

            var timeZone  = TimeZone ?? TimeZoneInfo.Utc;
            var begin     = Max(Offer1.NotBefore, Offer2.NotBefore);
            var end       = After(Min(Offer1.NotAfter, Offer2.NotAfter));

            if (begin.HasValue && end.HasValue && end.Value <= begin.Value)
                return false;

            var points    = new List<DateTimeOffset?> { begin };

            points.AddRange(ExceptionalPeriodsOf(Offer1).Concat(ExceptionalPeriodsOf(Offer2)).
                                SelectMany(period => new[] { period.Begin, period.End }).
                                Where     (timestamp => (!begin.HasValue || timestamp > begin.Value) && (!end.HasValue || timestamp < end.Value)).
                                Distinct  ().
                                Order     ().
                                Select    (timestamp => (DateTimeOffset?) timestamp));

            points.Add(end);

            for (var i = 0; i < points.Count - 1; i++)
                if (StretchOverlaps(Offer1, Offer2, points[i], points[i + 1], timeZone))
                    return true;

            return false;

        }

        #endregion

        #region (static) Overlap(Offer1, Offer2, TimeZone = null)

        /// <summary>
        /// Whether the given offers, both covering an EVSE in the given time zone, overlap there: for some of the same
        /// sessions, at some of the same times.
        /// </summary>
        /// <param name="Offer1">A charging tariff offer.</param>
        /// <param name="Offer2">Another charging tariff offer.</param>
        /// <param name="TimeZone">The time zone of the charging pool of the EVSE, UTC when none is given.</param>
        public static Boolean Overlap(ChargingTariffOffer  Offer1,
                                      ChargingTariffOffer  Offer2,
                                      TimeZoneInfo?        TimeZone   = null)

            => SessionsOverlap(Offer1, Offer2) &&
               TimesOverlap   (Offer1, Offer2, TimeZone);

        #endregion

        #region (static) Precedes(Offer1, Offer2)

        /// <summary>
        /// Whether the first offer applies in place of the second one, where two offers of an e-mobility provider came to
        /// overlap by the changes of others: the one with the later notBefore, of the same notBefore the one with the
        /// ordinal lower identification. An offer without a notBefore has the earliest one.
        /// </summary>
        public static Boolean Precedes(ChargingTariffOffer  Offer1,
                                       ChargingTariffOffer  Offer2)
        {

            var notBefore1 = Offer1.NotBefore ?? DateTimeOffset.MinValue;
            var notBefore2 = Offer2.NotBefore ?? DateTimeOffset.MinValue;

            return notBefore1 != notBefore2
                       ? notBefore1 > notBefore2
                       : String.CompareOrdinal(Offer1.Id.ToString(), Offer2.Id.ToString()) < 0;

        }

        #endregion


        #region (private static) StretchOverlaps(Offer1, Offer2, From, To, TimeZone)

        /// <summary>
        /// Whether the given offers are both open at some time from the given one, or ever before, to the other one, or for
        /// good: no boundary of an exceptional period of theirs lies in between, so each is closed, open, or open by its
        /// regular openings in all of it.
        /// </summary>
        private static Boolean StretchOverlaps(ChargingTariffOffer  Offer1,
                                               ChargingTariffOffer  Offer2,
                                               DateTimeOffset?      From,
                                               DateTimeOffset?      To,
                                               TimeZoneInfo         TimeZone)
        {

            // A time within it tells what is in effect in all of it; without a beginning and an end, nothing exceptional.
            var probe   = From ?? To?.AddTicks(-1);

            var open1   = OpenIn(Offer1.OpeningTimes, probe);
            var open2   = OpenIn(Offer2.OpeningTimes, probe);

            if (open1 == Openness.Closed || open2 == Openness.Closed)
                return false;

            if (open1 == Openness.Open && open2 == Openness.Open)
                return true;

            // One or both of them by their regular openings: a stretch of more than a week has every time of the week.
            var week1   = open1 == Openness.Regularly ? RegularWeekOf(Offer1.OpeningTimes!) : null;
            var week2   = open2 == Openness.Regularly ? RegularWeekOf(Offer2.OpeningTimes!) : null;

            if (!From.HasValue || !To.HasValue || To.Value - From.Value > TimeSpan.FromDays(8))
                return week1 is null ? Any(week2!)
                     : week2 is null ? Any(week1)
                     : Any(new BitArray(week1).And(week2));

            var periods1 = week1 is null ? [ (From.Value, To.Value) ] : RegularPeriodsOf(week1, From.Value, To.Value, TimeZone);
            var periods2 = week2 is null ? [ (From.Value, To.Value) ] : RegularPeriodsOf(week2, From.Value, To.Value, TimeZone);

            return periods1.Any(period1 => periods2.Any(period2 => period1.Begin < period2.End && period2.Begin < period1.End));

        }

        #endregion

        #region (private) Openness / (private static) OpenIn(OpeningTimes, Timestamp)

        private enum Openness
        {
            Closed,
            Open,
            Regularly
        }

        /// <summary>
        /// Whether the given opening times are closed at the given time by an exceptional closing, open by an exceptional
        /// opening or at any time, else open by their regular openings. Without a time, by their regular openings.
        /// </summary>
        private static Openness OpenIn(ImmutableOpeningTimes?  OpeningTimes,
                                       DateTimeOffset?         Timestamp)
        {

            if (OpeningTimes is null)
                return Openness.Open;

            if (Timestamp.HasValue && OpeningTimes.ExceptionalClosings.Any(period => period.Begin <= Timestamp.Value && Timestamp.Value < period.End))
                return Openness.Closed;

            if (OpeningTimes.IsOpen24Hours)
                return Openness.Open;

            if (Timestamp.HasValue && OpeningTimes.ExceptionalOpenings.Any(period => period.Begin <= Timestamp.Value && Timestamp.Value < period.End))
                return Openness.Open;

            return Openness.Regularly;

        }

        #endregion

        #region (private static) ExceptionalPeriodsOf(Offer)

        private static IEnumerable<ExceptionalPeriod> ExceptionalPeriodsOf(ChargingTariffOffer Offer)

            => Offer.OpeningTimes is ImmutableOpeningTimes openingTimes
                   ? openingTimes.ExceptionalOpenings.Concat(openingTimes.ExceptionalClosings)
                   : [];

        #endregion

        #region (private static) RegularWeekOf(OpeningTimes)

        /// <summary>
        /// The minutes of a week, from Monday 00:00 in local time, the given opening times are regularly open at. A period
        /// ending at midnight ends at the end of its day.
        /// </summary>
        private static BitArray RegularWeekOf(ImmutableOpeningTimes OpeningTimes)
        {

            var week = new BitArray(MinutesPerWeek);

            foreach (var (dayOfWeek, periods) in OpeningTimes.RegularOpenings)
            {

                var day = ((Int32) dayOfWeek + 6) % 7;

                foreach (var period in periods)
                {

                    var begin  = day * 1440 + period.PeriodBegin.Hour * 60 + period.PeriodBegin.Minute;
                    var end    = day * 1440 + period.PeriodEnd.  Hour * 60 + period.PeriodEnd.  Minute;

                    if (end <= begin)
                        end += 1440;

                    for (var minute = begin; minute < end; minute++)
                        week[minute % MinutesPerWeek] = true;

                }

            }

            return week;

        }

        #endregion

        #region (private static) RegularPeriodsOf(Week, From, To, TimeZone)

        /// <summary>
        /// The periods of absolute time from the given time to the other one the given week of local minutes is open in:
        /// a local time a change to daylight saving time skips is the first one after it.
        /// </summary>
        private static List<(DateTimeOffset Begin, DateTimeOffset End)> RegularPeriodsOf(BitArray        Week,
                                                                                          DateTimeOffset  From,
                                                                                          DateTimeOffset  To,
                                                                                          TimeZoneInfo    TimeZone)
        {

            var periods  = new List<(DateTimeOffset Begin, DateTimeOffset End)>();
            var day      = LocalTicks.DayOf(LocalTicks.At(From.UtcTicks, TimeZone)) - 1;
            var lastDay  = LocalTicks.DayOf(LocalTicks.At(To.  UtcTicks, TimeZone)) + 1;

            for (; day <= lastDay; day++)
            {

                var offset = ((Int32) LocalTicks.DayOfWeek(day) + 6) % 7 * 1440;

                for (var minute = 0; minute < 1440; minute++)
                {

                    if (!Week[offset + minute])
                        continue;

                    var first = minute;

                    while (minute < 1440 && Week[offset + minute])
                        minute++;

                    // Of a local time given twice the one of its standard time, the later one.
                    var begin  = LocalTicks.InstantsOf(LocalTicks.Of(day, first),  TimeZone).Max();
                    var end    = LocalTicks.InstantsOf(LocalTicks.Of(day, minute), TimeZone).Max();

                    if (begin < To.UtcTicks && From.UtcTicks < end)
                        periods.Add((begin < From.UtcTicks ? From : new DateTimeOffset(begin, TimeSpan.Zero),
                                     end   > To.  UtcTicks ? To   : new DateTimeOffset(end,   TimeSpan.Zero)));

                }

            }

            return periods;

        }

        #endregion

        #region (private static) Max(A, B) / Min(A, B) / After(Timestamp) / Any(Bits)

        private static DateTimeOffset? Max(DateTimeOffset? A, DateTimeOffset? B)
            => !A.HasValue ? B : !B.HasValue ? A : A.Value > B.Value ? A : B;

        private static DateTimeOffset? Min(DateTimeOffset? A, DateTimeOffset? B)
            => !A.HasValue ? B : !B.HasValue ? A : A.Value < B.Value ? A : B;

        /// <summary>
        /// The time right after the given inclusive end, the exclusive end.
        /// </summary>
        private static DateTimeOffset? After(DateTimeOffset? Timestamp)
            => Timestamp.HasValue && Timestamp.Value < DateTimeOffset.MaxValue ? Timestamp.Value.AddTicks(1) : null;

        private static Boolean Any(BitArray Bits)
            => Bits.Cast<Boolean>().Any(bit => bit);

        #endregion


        #region (protected override) ContentJSON()

        /// <inheritdoc/>
        protected override JObject ContentJSON()

            => ToJSON(Embedded: true);

        #endregion

        #region ToJSON(Embedded = false, CustomChargingTariffOfferSerializer = null)

        /// <summary>
        /// Return the JSON representation of this charging tariff offer, as its owner embeds it.
        /// </summary>
        /// <param name="Embedded">Whether this data structure is embedded into another data structure.</param>
        /// <param name="IncludeETags">Whether to include its ETags, which describe its content as its parent embeds it (ContentETag(…)), irrespective of the view options.</param>
        /// <param name="ETagDigestEncoding">The encoding of the digests of its ETags, Base64 by default.</param>
        /// <param name="CustomChargingTariffOfferSerializer">A delegate to serialize custom charging tariff offers.</param>
        public JObject ToJSON(Boolean                                                Embedded                              = false,
                              Boolean                                                IncludeETags                          = false,
                              ETagDigestEncoding?                                    ETagDigestEncoding                    = null,
                              CustomJObjectSerializerDelegate<ChargingTariffOffer>?  CustomChargingTariffOfferSerializer   = null)
        {

            var json = new JObject(
                           new JProperty(BasePropertyKeys.Id, Id.ToString())
                       );

            if (!Embedded)
                json.Add(BasePropertyKeys.Context,                  JSONLDContext);

            if (Name.IsNotNullOrEmpty())
                json.Add(BasePropertyKeys.Name,                     Name.ToJSON());

            if (Description.IsNotNullOrEmpty())
                json.Add(BasePropertyKeys.Description,              Description.ToJSON());

            if (DataSource is not null)
                json.Add(BasePropertyKeys.DataSource,               DataSource);

            if (ChargingTariff is not null)
                json.Add(PropertyKeys.ChargingTariff,               ChargingTariff.ToJSON(Embedded: true));

            if (Discount is not null)
                json.Add(PropertyKeys.Discount,                     Discount.ToJSON(Embedded: true));

            if (EVSEGroupIds.Length > 0)
                json.Add(PropertyKeys.EVSEGroupIds,                 POIJSON.IdsToJSON(EVSEGroupIds));

            if (ChargingStationGroupIds.Length > 0)
                json.Add(PropertyKeys.ChargingStationGroupIds,      POIJSON.IdsToJSON(ChargingStationGroupIds));

            if (ChargingPoolGroupIds.Length > 0)
                json.Add(PropertyKeys.ChargingPoolGroupIds,         POIJSON.IdsToJSON(ChargingPoolGroupIds));

            if (ChargingStationOperatorIds.Length > 0)
                json.Add(PropertyKeys.ChargingStationOperatorIds,   POIJSON.IdsToJSON(ChargingStationOperatorIds));

            if (NotBefore.HasValue)
                json.Add(PropertyKeys.NotBefore,                    NotBefore.Value.ToISO8601());

            if (NotAfter.HasValue)
                json.Add(PropertyKeys.NotAfter,                     NotAfter. Value.ToISO8601());

            if (OpeningTimes is not null)
                json.Add(PropertyKeys.OpeningTimes,                 OpeningTimes.ToJSON());

            if (Sessions.HasValue)
                json.Add(PropertyKeys.Sessions,                     Sessions.Value.ToString());

            if (EMobilityProviderIds.Length > 0)
                json.Add(PropertyKeys.EMobilityProviderIds,         POIJSON.IdsToJSON(EMobilityProviderIds));

            if (MaxSessionsPerContract.HasValue)
                json.Add(PropertyKeys.MaxSessionsPerContract,       MaxSessionsPerContract.Value);

            POIEntityMetadata.AddTo(json, Created, LastChangeDate, CustomData);

            if (ETagsProperty(IncludeETags, ETagDigestEncoding) is JProperty eTags)
                json.Add(eTags);

            return CustomChargingTariffOfferSerializer is not null
                       ? CustomChargingTariffOfferSerializer(this, json)
                       : json;

        }

        #endregion

        #region (static) TryParse(JSON, out ChargingTariffOffer, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON representation of a charging tariff offer.
        /// </summary>
        /// <param name="JSON">The JSON to parse.</param>
        /// <param name="ChargingTariffOffer">The parsed charging tariff offer.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JObject                                        JSON,
                                       [NotNullWhen(true)]  out ChargingTariffOffer?  ChargingTariffOffer,
                                       [NotNullWhen(false)] out String?               ErrorResponse)
        {

            ChargingTariffOffer = null;

            try
            {

                if (!JSON.ParseMandatory(BasePropertyKeys.Id,
                                         "charging tariff offer identification",
                                         ChargingTariffOffer_Id.TryParse,
                                         out ChargingTariffOffer_Id id,
                                         out ErrorResponse))
                {
                    return false;
                }

                var owner = $"the charging tariff offer '{id}'";

                if (JSON[BasePropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of {owner} must be '{JSONLDContext}'!";
                    return false;
                }

                if (!POIJSON.TryParseI18N  (JSON, BasePropertyKeys.Name,         "charging tariff offer name",         out var name,         out ErrorResponse) ||
                    !POIJSON.TryParseI18N  (JSON, BasePropertyKeys.Description,  "charging tariff offer description",  out var description,  out ErrorResponse) ||
                    !POIJSON.TryParseString(JSON, BasePropertyKeys.DataSource,   "data source",                        out var dataSource,   out ErrorResponse))
                {
                    return false;
                }

                #region What: a price of its own or a discount

                ChargingTariffOfferPrice?  chargingTariff  = null;
                ChargingTariffDiscount?    discount        = null;

                if (JSON[PropertyKeys.ChargingTariff] is JToken chargingTariffJSON &&
                    (chargingTariffJSON is not JObject chargingTariffObject ||
                     !ChargingTariffOfferPrice.TryParse(chargingTariffObject, owner, out chargingTariff, out ErrorResponse)))
                {
                    ErrorResponse ??= $"The price of {owner} must be a JSON object!";
                    return false;
                }

                if (JSON[PropertyKeys.Discount] is JToken discountJSON &&
                    (discountJSON is not JObject discountObject ||
                     !ChargingTariffDiscount.TryParse(discountObject, out discount, out ErrorResponse)))
                {
                    ErrorResponse ??= $"The discount of {owner} must be a JSON object!";
                    return false;
                }

                #endregion

                #region Where, when, for which sessions

                if (!POIJSON.TryParseIds(JSON, PropertyKeys.EVSEGroupIds,                "EVSE group identification",                EVSEGroup_Id.              TryParse, out ImmutableArray<EVSEGroup_Id>               evseGroupIds,                out ErrorResponse) ||
                    !POIJSON.TryParseIds(JSON, PropertyKeys.ChargingStationGroupIds,     "charging station group identification",    ChargingStationGroup_Id.   TryParse, out ImmutableArray<ChargingStationGroup_Id>    chargingStationGroupIds,     out ErrorResponse) ||
                    !POIJSON.TryParseIds(JSON, PropertyKeys.ChargingPoolGroupIds,        "charging pool group identification",       ChargingPoolGroup_Id.      TryParse, out ImmutableArray<ChargingPoolGroup_Id>       chargingPoolGroupIds,        out ErrorResponse) ||
                    !POIJSON.TryParseIds(JSON, PropertyKeys.ChargingStationOperatorIds,  "charging station operator identification", ChargingStationOperator_Id.TryParse, out ImmutableArray<ChargingStationOperator_Id> chargingStationOperatorIds,  out ErrorResponse) ||
                    !POIJSON.TryParseIds(JSON, PropertyKeys.EMobilityProviderIds,        "e-mobility provider identification",       EMobilityProvider_Id.      TryParse, out ImmutableArray<EMobilityProvider_Id>       eMobilityProviderIds,        out ErrorResponse))
                {
                    return false;
                }

                if (!POIEntityMetadata.TryParseTimestamp(JSON[PropertyKeys.NotBefore], $"{PropertyKeys.NotBefore} of the charging tariff offer", out var notBefore, out ErrorResponse) ||
                    !POIEntityMetadata.TryParseTimestamp(JSON[PropertyKeys.NotAfter],  $"{PropertyKeys.NotAfter} of the charging tariff offer",  out var notAfter,  out ErrorResponse))
                {
                    return false;
                }

                if (!POIJSON.TryParseObject<ImmutableOpeningTimes>(JSON, PropertyKeys.OpeningTimes, "opening times", ImmutableOpeningTimes.TryParse, out var openingTimes, out ErrorResponse))
                    return false;

                if (!POIJSON.TryParseEnum(JSON, PropertyKeys.Sessions, "sessions of the charging tariff offer", out ChargingTariffOfferSessions? sessions, out ErrorResponse))
                    return false;

                if (!POIJSON.TryParseInteger(JSON, PropertyKeys.MaxSessionsPerContract, "maximum of sessions per contract", out var maxSessionsPerContract, out ErrorResponse))
                    return false;

                if (maxSessionsPerContract < 1)
                {
                    ErrorResponse = $"The maximum of sessions per contract of {owner} must be at least 1!";
                    return false;
                }

                #endregion

                if (!POIEntityMetadata.TryParse(JSON,
                                                out var created,
                                                out var lastChange,
                                                out var customData,
                                                out ErrorResponse))
                {
                    return false;
                }

                ChargingTariffOffer = new ChargingTariffOffer(id,
                                                              name,
                                                              description,
                                                              chargingTariff,
                                                              discount,
                                                              evseGroupIds,
                                                              chargingStationGroupIds,
                                                              chargingPoolGroupIds,
                                                              chargingStationOperatorIds,
                                                              notBefore,
                                                              notAfter,
                                                              openingTimes,
                                                              sessions,
                                                              eMobilityProviderIds,
                                                              maxSessionsPerContract.HasValue ? (UInt32) maxSessionsPerContract.Value : null,
                                                              DataSource:  dataSource,
                                                              Created:     created,
                                                              LastChange:  lastChange,
                                                              CustomData:  customData);

                if (!TryCheckETagsOf(JSON, ChargingTariffOffer, out ErrorResponse))
                {
                    ChargingTariffOffer = null;
                    return false;
                }

                ErrorResponse = null;
                return true;

            }
            catch (Exception e)
            {
                ChargingTariffOffer  = null;
                ErrorResponse        = "The given JSON representation of a charging tariff offer is invalid: " + e.Message;
                return false;
            }

        }

        #endregion


        #region Operator overloading, IEquatable, IComparable

        /// <summary>
        /// Compares two charging tariff offers for equality by their identifications.
        /// </summary>
        public static Boolean operator == (ChargingTariffOffer? ChargingTariffOffer1, ChargingTariffOffer? ChargingTariffOffer2)

            => ReferenceEquals(ChargingTariffOffer1, ChargingTariffOffer2) ||
               (ChargingTariffOffer1 is not null && ChargingTariffOffer1.Equals(ChargingTariffOffer2));

        /// <summary>
        /// Compares two charging tariff offers for inequality by their identifications.
        /// </summary>
        public static Boolean operator != (ChargingTariffOffer? ChargingTariffOffer1, ChargingTariffOffer? ChargingTariffOffer2)

            => !(ChargingTariffOffer1 == ChargingTariffOffer2);

        /// <inheritdoc/>
        public override Int32 CompareTo(Object? Object)

            => Object is ChargingTariffOffer chargingTariffOffer
                   ? CompareTo(chargingTariffOffer)
                   : throw new ArgumentException("The given object is not a charging tariff offer!", nameof(Object));

        /// <inheritdoc/>
        public Int32 CompareTo(ChargingTariffOffer? ChargingTariffOffer)

            => ChargingTariffOffer is null
                   ? throw new ArgumentNullException(nameof(ChargingTariffOffer), "The given charging tariff offer must not be null!")
                   : Id.CompareTo(ChargingTariffOffer.Id);

        /// <inheritdoc/>
        public override Boolean Equals(Object? Object)

            => Object is ChargingTariffOffer chargingTariffOffer &&
               Equals(chargingTariffOffer);

        /// <inheritdoc/>
        public Boolean Equals(ChargingTariffOffer? ChargingTariffOffer)

            => ChargingTariffOffer is not null &&
               Id.Equals(ChargingTariffOffer.Id);

        /// <inheritdoc/>
        public override Int32 GetHashCode()

            => Id.GetHashCode();

        /// <inheritdoc/>
        public override String ToString()

            => Id.ToString();

        #endregion

    }

}

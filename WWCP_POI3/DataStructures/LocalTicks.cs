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

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Local times as ticks since 0001-01-01T00:00 local time, before it negative: a local time, and a day before or after
    /// one, may be none a DateTime holds, 0001-01-01 and 9999-12-31 having neighbours as every other day.
    /// </summary>
    internal static class LocalTicks
    {

        #region OffsetAt(Instant, TimeZone)

        /// <summary>
        /// The offset of the given time zone from UTC at the given UTC ticks.
        /// </summary>
        public static Int64 OffsetAt(Int64 Instant, TimeZoneInfo TimeZone)

            => TimeZone.GetUtcOffset(
                   new DateTimeOffset(Math.Clamp(Instant, 0, DateTimeOffset.MaxValue.UtcTicks), TimeSpan.Zero)
               ).Ticks;

        #endregion

        #region At(Instant, TimeZone)

        /// <summary>
        /// The local time of the given UTC ticks.
        /// </summary>
        public static Int64 At(Int64 Instant, TimeZoneInfo TimeZone)

            => Instant + OffsetAt(Instant, TimeZone);

        #endregion

        #region Of(Day, Minute)

        /// <summary>
        /// The local time of the given minute of the given day.
        /// </summary>
        public static Int64 Of(Int64 Day, Int32 Minute)

            => Day * TimeSpan.TicksPerDay + Minute * TimeSpan.TicksPerMinute;

        #endregion

        #region DayOf(Local) / DayOfWeek(Day)

        /// <summary>
        /// The day of the given local time, 0001-01-01 being 0, as the DayNumber of a DateOnly.
        /// </summary>
        public static Int64 DayOf(Int64 Local)

            => (Local - (Local % TimeSpan.TicksPerDay + TimeSpan.TicksPerDay) % TimeSpan.TicksPerDay) / TimeSpan.TicksPerDay;

        /// <summary>
        /// The day of the week of the given day: 0001-01-01 is a Monday.
        /// </summary>
        public static DayOfWeek DayOfWeek(Int64 Day)

            => (DayOfWeek) (((Day + 1) % 7 + 7) % 7);

        #endregion

        #region InstantsOf(Local, TimeZone)

        /// <summary>
        /// The UTC ticks of the given local time: two when the end of daylight saving time gives it twice, and those of the
        /// first one after it when the beginning of daylight saving time skips it.
        /// </summary>
        public static Int64[] InstantsOf(Int64 Local, TimeZoneInfo TimeZone)
        {

            if (TimeZone == TimeZoneInfo.Utc)
                return [ Local ];

            // No DateTime: the offset of the time zone does not change there.
            if (Local < 0 || Local > DateTime.MaxValue.Ticks)
                return [ Local - OffsetAt(Local, TimeZone) ];

            var local = new DateTime(Local, DateTimeKind.Unspecified);

            while (TimeZone.IsInvalidTime(local))
                local = local.AddMinutes(1);

            return TimeZone.IsAmbiguousTime(local)
                       ? [ .. TimeZone.GetAmbiguousTimeOffsets(local).Select(offset => local.Ticks - offset.Ticks) ]
                       : [ local.Ticks - TimeZone.GetUtcOffset(local).Ticks ];

        }

        #endregion

    }

}

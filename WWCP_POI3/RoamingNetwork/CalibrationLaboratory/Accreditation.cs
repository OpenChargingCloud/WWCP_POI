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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// An accreditation of a calibration laboratory by a national accreditation body, e.g. the DAkkS under ISO/IEC 17025,
    /// as the roaming network operator states it (SPECIFICATION.md 4.1): an immutable value without an identification of
    /// its own, named by its accreditation body and its number, which no other accreditation of the roaming network has.
    /// </summary>
    public sealed class Accreditation : IEquatable<Accreditation>
    {

        #region Data

        /// <summary>
        /// The standard of the competence of testing and calibration laboratories, ISO/IEC 17025:2017.
        /// </summary>
        public const String ISO_IEC_17025_2017 = "ISO/IEC 17025:2017";

        /// <summary>
        /// The standards an accreditation may name, so far ISO/IEC 17025:2017 alone.
        /// </summary>
        public static readonly ImmutableHashSet<String> Standards = ImmutableHashSet.Create(StringComparer.Ordinal,
                                                                                             ISO_IEC_17025_2017);

        /// <summary>
        /// The types of items an accreditation may cover: charging stations and energy meters (QIDigitalItem).
        /// </summary>
        public static readonly ImmutableHashSet<String> ItemTypeValues = ImmutableHashSet.Create(StringComparer.Ordinal,
                                                                                                  QIDigitalItem.ChargingStationType,
                                                                                                  QIDigitalItem.EnergyMeterType);

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of the national accreditation body, e.g. DAkkS.
            /// </summary>
            public const String  AccreditationBody  = "accreditationBody";

            /// <summary>
            /// The property of its number, e.g. D-K-15071-01-00.
            /// </summary>
            public const String  Number             = "number";

            /// <summary>
            /// The property of the standard it is granted under, e.g. ISO/IEC 17025:2017.
            /// </summary>
            public const String  Standard           = "standard";

            /// <summary>
            /// The property of the types of items it covers.
            /// </summary>
            public const String  ItemTypes          = "itemTypes";

            /// <summary>
            /// The property of the description of its scope.
            /// </summary>
            public const String  Scope              = "scope";

            /// <summary>
            /// The property of the URL of the annex of its certificate.
            /// </summary>
            public const String  ScopeURL           = "scopeURL";

            /// <summary>
            /// The property of when it begins to hold.
            /// </summary>
            public const String  ValidFrom          = "validFrom";

            /// <summary>
            /// The property of when it stops holding.
            /// </summary>
            public const String  ValidUntil         = "validUntil";

            /// <summary>
            /// All of them.
            /// </summary>
            public static readonly ImmutableHashSet<String> All = ImmutableHashSet.Create(StringComparer.Ordinal,
                                                                                           AccreditationBody,
                                                                                           Number,
                                                                                           Standard,
                                                                                           ItemTypes,
                                                                                           Scope,
                                                                                           ScopeURL,
                                                                                           ValidFrom,
                                                                                           ValidUntil);

        }

        #endregion


        /// <summary>
        /// The national accreditation body, e.g. DAkkS, UKAS or COFRAC, trimmed, as given.
        /// </summary>
        public String                  AccreditationBody    { get; }

        /// <summary>
        /// Its number as its accreditation body gives it, trimmed, as given.
        /// </summary>
        public String                  Number               { get; }

        /// <summary>
        /// The standard it is granted under, one of Standards.
        /// </summary>
        public String                  Standard             { get; }

        /// <summary>
        /// The types of items it covers, ChargingStation and EnergyMeter, in their ordinal order: the part of its scope a
        /// verifier checks.
        /// </summary>
        public ImmutableArray<String>  ItemTypes            { get; }

        /// <summary>
        /// The description of its scope, for people; not checked.
        /// </summary>
        public ImmutableI18NString?    Scope                { get; }

        /// <summary>
        /// The URL of the annex of its certificate, describing its scope.
        /// </summary>
        public URL?                    ScopeURL             { get; }

        /// <summary>
        /// When it begins to hold.
        /// </summary>
        public DateTimeOffset          ValidFrom            { get; }

        /// <summary>
        /// When it stops holding, after ValidFrom.
        /// </summary>
        public DateTimeOffset          ValidUntil           { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new accreditation of a calibration laboratory.
        /// </summary>
        /// <param name="AccreditationBody">The national accreditation body, e.g. DAkkS, trimmed.</param>
        /// <param name="Number">Its number as its accreditation body gives it, trimmed.</param>
        /// <param name="ItemTypes">The types of items it covers, ChargingStation and EnergyMeter, at least one.</param>
        /// <param name="ValidFrom">When it begins to hold.</param>
        /// <param name="ValidUntil">When it stops holding, after ValidFrom.</param>
        /// <param name="Standard">The standard it is granted under, ISO/IEC 17025:2017 unless given.</param>
        /// <param name="Scope">The description of its scope, for people.</param>
        /// <param name="ScopeURL">The URL of the annex of its certificate.</param>
        public Accreditation(String                AccreditationBody,
                             String                Number,
                             IEnumerable<String>   ItemTypes,
                             DateTimeOffset        ValidFrom,
                             DateTimeOffset        ValidUntil,
                             String?               Standard   = null,
                             ImmutableI18NString?  Scope      = null,
                             URL?                  ScopeURL   = null)
        {

            if (String.IsNullOrEmpty(AccreditationBody) || AccreditationBody.Trim() != AccreditationBody)
                throw new ArgumentException($"The accreditation body '{AccreditationBody}' of an accreditation must be a nonempty text without leading or trailing white space!", nameof(AccreditationBody));

            if (String.IsNullOrEmpty(Number) || Number.Trim() != Number)
                throw new ArgumentException($"The number '{Number}' of an accreditation of '{AccreditationBody}' must be a nonempty text without leading or trailing white space!", nameof(Number));

            Standard ??= ISO_IEC_17025_2017;

            if (!Standards.Contains(Standard))
                throw new ArgumentException($"The standard '{Standard}' of the accreditation '{Number}' of '{AccreditationBody}' is unknown: it is one of {String.Join(", ", Standards.Order(StringComparer.Ordinal).Select(standard => $"'{standard}'"))}!", nameof(Standard));

            var itemTypes = (ItemTypes ?? []).ToArray();

            if (itemTypes.Length == 0)
                throw new ArgumentException($"The accreditation '{Number}' of '{AccreditationBody}' must cover at least one type of item!", nameof(ItemTypes));

            foreach (var itemType in itemTypes)
                if (itemType is null || !ItemTypeValues.Contains(itemType))
                    throw new ArgumentException($"The type of item '{itemType}' of the accreditation '{Number}' of '{AccreditationBody}' is unknown: it is '{QIDigitalItem.ChargingStationType}' or '{QIDigitalItem.EnergyMeterType}'!", nameof(ItemTypes));

            if (itemTypes.Distinct(StringComparer.Ordinal).Count() != itemTypes.Length)
                throw new ArgumentException($"The accreditation '{Number}' of '{AccreditationBody}' names each type of item once!", nameof(ItemTypes));

            if (ValidFrom >= ValidUntil)
                throw new ArgumentException($"The accreditation '{Number}' of '{AccreditationBody}' must begin to hold before it stops holding!", nameof(ValidUntil));

            this.AccreditationBody  = AccreditationBody;
            this.Number             = Number;
            this.Standard           = Standard;
            this.ItemTypes          = [ .. itemTypes.Order(StringComparer.Ordinal) ];
            this.Scope              = Scope.IsNotNullOrEmpty() ? Scope : null;
            this.ScopeURL           = ScopeURL;
            this.ValidFrom          = ValidFrom.ToUniversalTime();
            this.ValidUntil         = ValidUntil.ToUniversalTime();

        }

        #endregion


        #region Covers(ItemType, At)

        /// <summary>
        /// Whether it covers the given type of item at the given time: ValidFrom &lt;= At &lt;= ValidUntil.
        /// </summary>
        public Boolean Covers(String          ItemType,
                              DateTimeOffset  At)

            => ItemTypes.Contains(ItemType) &&
               ValidFrom <= At             &&
               At        <= ValidUntil;

        #endregion

        #region CoversDay(ItemType, Day)

        /// <summary>
        /// Whether it covers the given type of item at every instant of the given UTC day, from 00:00:00.000Z to
        /// 23:59:59.999Z.
        /// </summary>
        public Boolean CoversDay(String    ItemType,
                                 DateOnly  Day)

            => Covers(ItemType, StartOf(Day)) &&
               Covers(ItemType, EndOf  (Day));

        #endregion

        #region (static) StartOf(Day) / EndOf(Day)

        /// <summary>
        /// The first instant of the given UTC day, 00:00:00.000Z.
        /// </summary>
        public static DateTimeOffset StartOf(DateOnly Day)
            => new (Day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        /// <summary>
        /// The last instant of the given UTC day, as timestamps are written: 23:59:59.999Z.
        /// </summary>
        public static DateTimeOffset EndOf(DateOnly Day)
            => StartOf(Day).AddDays(1).AddMilliseconds(-1);

        #endregion

        #region (static) OrderOf(Accreditation1, Accreditation2)

        /// <summary>
        /// The order of accreditations in their calibration laboratory: by their accreditation body, then their number,
        /// ordinally, as written (SPECIFICATION.md 2).
        /// </summary>
        public static Int32 OrderOf(Accreditation  Accreditation1,
                                    Accreditation  Accreditation2)
        {

            var byBody = String.CompareOrdinal(Accreditation1.AccreditationBody, Accreditation2.AccreditationBody);

            return byBody != 0
                       ? byBody
                       : String.CompareOrdinal(Accreditation1.Number, Accreditation2.Number);

        }

        #endregion

        #region (static) Ordered(Accreditations)

        /// <summary>
        /// The given accreditations in their order (OrderOf).
        /// </summary>
        public static IEnumerable<Accreditation> Ordered(IEnumerable<Accreditation> Accreditations)

            => Accreditations.Order(Comparer<Accreditation>.Create(OrderOf));

        #endregion

        #region SameAs(Accreditation)

        /// <summary>
        /// Whether the given accreditation names the same one: the same accreditation body and number, both compared
        /// without case (SPECIFICATION.md 2).
        /// </summary>
        public Boolean SameAs(Accreditation Accreditation)

            => PairComparer.Equals(PairOf(this), PairOf(Accreditation));

        #endregion

        #region (static) Duplicate(Accreditations)

        /// <summary>
        /// The first of the given accreditations naming the same one as an earlier one (SameAs), or null.
        /// </summary>
        public static Accreditation? Duplicate(IEnumerable<Accreditation> Accreditations)
        {

            var seen = new HashSet<(String, String)>(PairComparer);

            foreach (var accreditation in Accreditations)
                if (!seen.Add(PairOf(accreditation)))
                    return accreditation;

            return null;

        }

        /// <summary>
        /// The accreditation body and the number of the given accreditation, as one key for PairComparer.
        /// </summary>
        internal static (String, String) PairOf(Accreditation Accreditation)

            => (Accreditation.AccreditationBody, Accreditation.Number);

        /// <summary>
        /// Compares the keys of PairOf, both texts without case (SPECIFICATION.md 2).
        /// </summary>
        internal static readonly IEqualityComparer<(String, String)> PairComparer = new PairEqualityComparer();

        private sealed class PairEqualityComparer : IEqualityComparer<(String, String)>
        {

            public Boolean Equals((String, String) Pair1, (String, String) Pair2)

                => String.Equals(Pair1.Item1, Pair2.Item1, StringComparison.OrdinalIgnoreCase) &&
                   String.Equals(Pair1.Item2, Pair2.Item2, StringComparison.OrdinalIgnoreCase);

            public Int32 GetHashCode((String, String) Pair)

                => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Pair.Item1),
                                    StringComparer.OrdinalIgnoreCase.GetHashCode(Pair.Item2));

        }

        #endregion


        #region (static) TryParse(JSON, out Accreditation, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON representation of an accreditation as the content holds it (SPECIFICATION.md 2,
        /// Written forms): no other property, its types of items in their ordinal order, its texts trimmed and its
        /// timestamps written as yyyy-MM-ddTHH:mm:ss.fffZ.
        /// </summary>
        /// <param name="JSON">The JSON to parse.</param>
        /// <param name="Accreditation">The parsed accreditation.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JObject                                  JSON,
                                       [NotNullWhen(true)]  out Accreditation?  Accreditation,
                                       [NotNullWhen(false)] out String?         ErrorResponse)
        {

            Accreditation = null;

            try
            {

                if (JSON.Properties().FirstOrDefault(property => !PropertyKeys.All.Contains(property.Name)) is JProperty unknown)
                {
                    ErrorResponse = $"An accreditation has no property '{unknown.Name}'!";
                    return false;
                }

                if (!POIJSON.TryParseString (JSON, PropertyKeys.AccreditationBody, "accreditation body",              out var accreditationBody, out ErrorResponse) ||
                    !POIJSON.TryParseString (JSON, PropertyKeys.Number,            "number of an accreditation",      out var number,            out ErrorResponse) ||
                    !POIJSON.TryParseString (JSON, PropertyKeys.Standard,          "standard of an accreditation",    out var standard,          out ErrorResponse) ||
                    !POIJSON.TryParseStrings(JSON, PropertyKeys.ItemTypes,         "types of items of an accreditation", out var itemTypes,      out ErrorResponse) ||
                    !POIJSON.TryParseI18N   (JSON, PropertyKeys.Scope,             "scope of an accreditation",       out var scope,             out ErrorResponse) ||
                    !POIJSON.TryParseText   (JSON, PropertyKeys.ScopeURL,          "scope URL of an accreditation",   URL.TryParse, out URL? scopeURL, out ErrorResponse) ||
                    !TryParseTimestamp      (JSON, PropertyKeys.ValidFrom,                                            out var validFrom,         out ErrorResponse) ||
                    !TryParseTimestamp      (JSON, PropertyKeys.ValidUntil,                                           out var validUntil,        out ErrorResponse))
                {
                    return false;
                }

                if (accreditationBody is null || number is null || standard is null || itemTypes.IsDefaultOrEmpty || !validFrom.HasValue || !validUntil.HasValue)
                {
                    ErrorResponse = "An accreditation needs its accreditation body, its number, its standard, the types of items it covers, and when it begins and stops holding!";
                    return false;
                }

                if (!itemTypes.SequenceEqual(itemTypes.Order(StringComparer.Ordinal)))
                {
                    ErrorResponse = $"The types of items of the accreditation '{number}' of '{accreditationBody}' are written in their ordinal order!";
                    return false;
                }

                Accreditation  = new Accreditation(accreditationBody,
                                                   number,
                                                   itemTypes,
                                                   validFrom.Value,
                                                   validUntil.Value,
                                                   standard,
                                                   scope,
                                                   scopeURL);

                ErrorResponse  = null;
                return true;

            }
            catch (Exception e)
            {
                Accreditation  = null;
                ErrorResponse  = "The given JSON representation of an accreditation is invalid: " + e.Message;
                return false;
            }

        }

        #endregion

        #region (private static) TryParseTimestamp(JSON, PropertyName, out Timestamp, out ErrorResponse)

        /// <summary>
        /// An optional timestamp, written as the content holds it: yyyy-MM-ddTHH:mm:ss.fffZ.
        /// </summary>
        private static Boolean TryParseTimestamp(JObject                           JSON,
                                                 String                            PropertyName,
                                                 out DateTimeOffset?               Timestamp,
                                                 [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Timestamp      = null;
            ErrorResponse  = null;

            if (JSON[PropertyName] is not JToken value)
                return true;

            if (value.Type != JTokenType.String)
            {
                ErrorResponse = $"The {PropertyName} of an accreditation must be a text!";
                return false;
            }

            var text = value.Value<String>()!;

            if (!DateTimeOffset.TryParseExact(text,
                                              "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                                              CultureInfo.InvariantCulture,
                                              DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                              out var timestamp) ||
                timestamp.ToISO8601() != text)
            {
                ErrorResponse = $"The {PropertyName} of an accreditation must be written as yyyy-MM-ddTHH:mm:ss.fffZ, not '{text}'!";
                return false;
            }

            Timestamp = timestamp;
            return true;

        }

        #endregion

        #region ToJSON()

        /// <summary>
        /// Return the JSON representation of this accreditation, as its calibration laboratory embeds it.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(
                           new JProperty(PropertyKeys.AccreditationBody,  AccreditationBody),
                           new JProperty(PropertyKeys.Number,             Number),
                           new JProperty(PropertyKeys.Standard,           Standard),
                           new JProperty(PropertyKeys.ItemTypes,          new JArray(ItemTypes))
                       );

            if (Scope.IsNotNullOrEmpty())
                json.Add(PropertyKeys.Scope,     Scope.ToJSON());

            if (ScopeURL.HasValue)
                json.Add(PropertyKeys.ScopeURL,  ScopeURL.Value.ToString());

            json.Add(PropertyKeys.ValidFrom,     ValidFrom. ToISO8601());
            json.Add(PropertyKeys.ValidUntil,    ValidUntil.ToISO8601());

            return json;

        }

        #endregion


        #region IEquatable<Accreditation>

        /// <inheritdoc/>
        public Boolean Equals(Accreditation? Accreditation)

            => Accreditation is not null &&
               CanonicalJSON.Serialize(ToJSON()) == CanonicalJSON.Serialize(Accreditation.ToJSON());

        /// <inheritdoc/>
        public override Boolean Equals(Object? Object)

            => Object is Accreditation accreditation &&
               Equals(accreditation);

        /// <inheritdoc/>
        public override Int32 GetHashCode()

            => PairComparer.GetHashCode(PairOf(this));

        #endregion

        #region (override) ToString()

        /// <inheritdoc/>
        public override String ToString()

            => $"{AccreditationBody} {Number}";

        #endregion

    }

}

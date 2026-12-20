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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Hermod.Mail;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The admin status of a calibration laboratory changed.
    /// </summary>
    public delegate Task OnCalibrationLaboratoryAdminStatusChangedDelegate(DateTimeOffset                                        Timestamp,
                                                                              EventTracking_Id                                      EventTrackingId,
                                                                              CalibrationLaboratory                              CalibrationLaboratory,
                                                                              Timestamped<CalibrationLaboratoryAdminStatusType>  OldStatus,
                                                                              Timestamped<CalibrationLaboratoryAdminStatusType>  NewStatus,
                                                                              Context?                                              DataSource);

    /// <summary>
    /// The status of a calibration laboratory changed.
    /// </summary>
    public delegate Task OnCalibrationLaboratoryStatusChangedDelegate(DateTimeOffset                                   Timestamp,
                                                                         EventTracking_Id                                 EventTrackingId,
                                                                         CalibrationLaboratory                         CalibrationLaboratory,
                                                                         Timestamped<CalibrationLaboratoryStatusType>  OldStatus,
                                                                         Timestamped<CalibrationLaboratoryStatusType>  NewStatus,
                                                                         Context?                                         DataSource);


    /// <summary>
    /// A calibration laboratory, e.g. one accredited by the DAkkS under ISO/IEC 17025, a party of its roaming network
    /// (SPECIFICATION.md 4.1): the roaming network operator adds and removes it, with its keys, and states its
    /// accreditations; it changes its other properties itself. It signs the calibration certificates of single charging
    /// stations and energy meters, outside the history, as JSON-LD or as XML of the PTB (SPECIFICATION.md 14.10), with
    /// signing keys that may sign "calibrationCertificates". It embeds no child arrays, and no content names it.
    /// </summary>
    /// <remarks>
    /// A laboratory is no conformity assessment body: an accredited laboratory is no notified body. One that is both is a
    /// party of each kind, of the same identification if it likes. Unlike a body, a laboratory always has keys: nobody
    /// signs its calibration certificates in its place.
    /// </remarks>
    public sealed class CalibrationLaboratory : AImmutableEMobilityEntity<CalibrationLaboratory_Id,
                                                                             CalibrationLaboratoryAdminStatusType,
                                                                             CalibrationLaboratoryStatusType>,
                                                   IEquatable<CalibrationLaboratory>,
                                                   IComparable<CalibrationLaboratory>,
                                                   IPOIParty
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/calibrationLaboratory/v1";

        /// <summary>
        /// The usages a signing key of a calibration laboratory may name (SPECIFICATION.md 4.1).
        /// </summary>
        public static readonly ImmutableHashSet<String> SigningKeyUsages = ImmutableHashSet.Create(StringComparer.Ordinal,
                                                                                                    POIKeyUsages.Party,
                                                                                                    POIKeyUsages.CalibrationCertificates);

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of its logos: at most one, as of a charging station operator.
            /// </summary>
            public const String  Logos                               = POIJSON.ContactKeys.Logos;

            /// <summary>
            /// The property of the URI of its logo.
            /// </summary>
            public const String  LogoURI                             = POIJSON.ContactKeys.LogoURI;

            /// <summary>
            /// The property of its address.
            /// </summary>
            public const String  Address                             = POIJSON.ContactKeys.Address;

            /// <summary>
            /// The property of its geographical location.
            /// </summary>
            public const String  GeoLocation                         = POIJSON.ContactKeys.GeoLocation;

            /// <summary>
            /// The property of its telephone number.
            /// </summary>
            public const String  Telephone                           = POIJSON.ContactKeys.Telephone;

            /// <summary>
            /// The property of its e-mail address.
            /// </summary>
            public const String  EMailAddress                        = POIJSON.ContactKeys.EMailAddress;

            /// <summary>
            /// The property of its homepage.
            /// </summary>
            public const String  Homepage                            = POIJSON.ContactKeys.Homepage;

            /// <summary>
            /// The property of its hotline phone number.
            /// </summary>
            public const String  HotlinePhoneNumber                  = POIJSON.ContactKeys.HotlinePhoneNumber;

            /// <summary>
            /// The property of the URL of its terms and conditions.
            /// </summary>
            public const String  TermsAndConditions                  = POIJSON.ContactKeys.TermsAndConditions;

            /// <summary>
            /// The property of its accreditations, which the roaming network operator states.
            /// </summary>
            public const String  Accreditations                      = "accreditations";

            /// <summary>
            /// The property of its signing keys.
            /// </summary>
            public const String  SigningKeys                         = POIPartyKeys.SigningKeysProperty;

            /// <summary>
            /// The property of its identity keys.
            /// </summary>
            public const String  IdentityKeys                        = POIPartyKeys.IdentityKeysProperty;

        }

        #endregion

        /// <summary>
        /// The URL of its logo.
        /// </summary>
        public URL?                                           Logo                              { get; }

        /// <summary>
        /// The address of the headquarters.
        /// </summary>
        public Address?                                       Address                           { get; }

        /// <summary>
        /// The geographical location of the headquarters.
        /// </summary>
        public GeoCoordinate?                                 GeoLocation                       { get; }

        /// <summary>
        /// The telephone number of its office.
        /// </summary>
        public PhoneNumber?                                   Telephone                         { get; }

        /// <summary>
        /// The e-mail address of its office, also with a name: "Example Office &lt;info@example.org&gt;".
        /// </summary>
        public EMailAddress?                                  EMailAddress                      { get; }

        /// <summary>
        /// The homepage.
        /// </summary>
        public URL?                                           Homepage                          { get; }

        /// <summary>
        /// The hotline phone number.
        /// </summary>
        public PhoneNumber?                                   HotlinePhoneNumber                { get; }

        /// <summary>
        /// The URL of its terms and conditions.
        /// </summary>
        public URL?                                           TermsAndConditionsURL             { get; }

        /// <summary>
        /// The licenses of its data, ordered by their identifications.
        /// </summary>
        public ImmutableArray<DataLicense>                    DataLicenses                      { get; }

        /// <summary>
        /// Its accreditations, ordered by their accreditation body, then their number, as the roaming network operator
        /// states them.
        /// </summary>
        public ImmutableArray<Accreditation>                  Accreditations                    { get; }

        /// <summary>
        /// Its signing keys: it signs its own properties and its calibration certificates with them, each naming at most
        /// the usages "party" and "calibrationCertificates".
        /// </summary>
        public ImmutableArray<POIPublicKey>                   SigningKeys                       { get; }

        /// <summary>
        /// Its identity keys, signing changes of its keys.
        /// </summary>
        public ImmutableArray<POIPublicKey>                   IdentityKeys                      { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new calibration laboratory.
        /// </summary>
        public CalibrationLaboratory(CalibrationLaboratory_Id                                Id,
                                        ImmutableI18NString?                                       Name                               = null,
                                        ImmutableI18NString?                                       Description                        = null,

                                        URL?                                                       Logo                               = null,
                                        Address?                                                   Address                            = null,
                                        GeoCoordinate?                                             GeoLocation                        = null,
                                        PhoneNumber?                                               Telephone                          = null,
                                        EMailAddress?                                              EMailAddress                       = null,
                                        URL?                                                       Homepage                           = null,
                                        PhoneNumber?                                               HotlinePhoneNumber                 = null,
                                        URL?                                                       TermsAndConditionsURL              = null,
                                        IEnumerable<DataLicense>?                                  DataLicenses                       = null,

                                        IEnumerable<Accreditation>?                                Accreditations                     = null,

                                        IEnumerable<POIPublicKey>?                                 IdentityKeys                       = null,
                                        IEnumerable<POIPublicKey>?                                 SigningKeys                        = null,

                                        Timestamped<CalibrationLaboratoryAdminStatusType>?      InitialAdminStatus                 = null,
                                        Timestamped<CalibrationLaboratoryStatusType>?           InitialStatus                      = null,
                                        UInt16?                                                    MaxAdminStatusScheduleSize         = null,
                                        UInt16?                                                    MaxStatusScheduleSize              = null,

                                        String?                                                    DataSource                         = null,
                                        DateTimeOffset?                                            Created                            = null,
                                        DateTimeOffset?                                            LastChange                         = null,

                                        CustomDataNew?                                             CustomData                         = null,
                                        UserDefinedDictionary?                                     InternalData                       = null)

            : base(Id,
                   Name ?? I18NString.Create($"Calibration Laboratory '{Id}'"),
                   Description,

                   // Since its creation, unless told otherwise.
                   InitialAdminStatus         ?? new Timestamped<CalibrationLaboratoryAdminStatusType>(Created ?? Timestamp.Now, CalibrationLaboratoryAdminStatusType.Operational),
                   InitialStatus              ?? new Timestamped<CalibrationLaboratoryStatusType>     (Created ?? Timestamp.Now, CalibrationLaboratoryStatusType.Available),
                   MaxAdminStatusScheduleSize ?? DefaultMaxAdminStatusScheduleSize,
                   MaxStatusScheduleSize      ?? DefaultMaxStatusScheduleSize,

                   DataSource,
                   Created,
                   LastChange,

                   CustomData,
                   InternalData)

        {

            this.Logo                   = Logo;
            this.Address                = Address;
            this.GeoLocation            = GeoLocation;
            this.Telephone              = Telephone;
            this.EMailAddress           = EMailAddress;
            this.Homepage               = Homepage;
            this.HotlinePhoneNumber     = HotlinePhoneNumber;
            this.TermsAndConditionsURL  = TermsAndConditionsURL;

            var dataLicenses = (DataLicenses ?? []).ToArray();

            if (dataLicenses.Any(dataLicense => dataLicense is null))
                throw new ArgumentException($"The data licenses of the calibration laboratory '{Id}' must not contain null entries!", nameof(DataLicenses));

            if (dataLicenses.Select(dataLicense => dataLicense.Id).Distinct().Count() != dataLicenses.Length)
                throw new ArgumentException($"A data license of the calibration laboratory '{Id}' must not be given twice!", nameof(DataLicenses));

            this.DataLicenses           = [ .. dataLicenses.Ordered() ];

            var accreditations = (Accreditations ?? []).ToArray();

            if (accreditations.Any(accreditation => accreditation is null))
                throw new ArgumentException($"The accreditations of the calibration laboratory '{Id}' must not contain null entries!", nameof(Accreditations));

            if (Accreditation.Duplicate(accreditations) is Accreditation twice)
                throw new ArgumentException($"The accreditation '{twice.Number}' of '{twice.AccreditationBody}' of the calibration laboratory '{Id}' must not be given twice!", nameof(Accreditations));

            this.Accreditations         = [ .. Accreditation.Ordered(accreditations) ];

            (this.SigningKeys, this.IdentityKeys) = POIPartyKeys.Check(SigningKeys, IdentityKeys, $"the calibration laboratory '{Id}'", SigningKeyUsages);

        }

        #endregion


        #region TryGetAccreditation(ItemType, SignedAt, out Accreditation, Code = null)

        /// <summary>
        /// Try to get an accreditation of this laboratory covering the given type of item (QIDigitalItem) and valid at the
        /// given time, the one numbered by the given code where one is given (SPECIFICATION.md 14.10).
        /// </summary>
        /// <param name="ItemType">The type of the item calibrated, ChargingStation or EnergyMeter.</param>
        /// <param name="SignedAt">When the certificate was signed.</param>
        /// <param name="Accreditation">The accreditation found.</param>
        /// <param name="Code">The calibration laboratory code of the certificate, if it names one.</param>
        public Boolean TryGetAccreditation(String                                   ItemType,
                                           DateTimeOffset                           SignedAt,
                                           [NotNullWhen(true)] out Accreditation?   Accreditation,
                                           String?                                  Code   = null)
        {

            Accreditation = Accreditations.FirstOrDefault(accreditation => accreditation.Covers(ItemType, SignedAt) &&
                                                                            (Code is null || String.Equals(accreditation.Number, Code, StringComparison.OrdinalIgnoreCase)));

            return Accreditation is not null;

        }

        #endregion

        #region TryGetAccreditationOnDay(ItemType, IssueDate, out Accreditation, Code = null)

        /// <summary>
        /// Try to get an accreditation of this laboratory covering the given type of item (QIDigitalItem) and valid
        /// throughout the given UTC day, the one numbered by the given code where one is given (concepts/QIDigital.md 3.4).
        /// </summary>
        /// <param name="ItemType">The type of the item calibrated, ChargingStation or EnergyMeter.</param>
        /// <param name="IssueDate">The issue date of the certificate.</param>
        /// <param name="Accreditation">The accreditation found.</param>
        /// <param name="Code">The calibration laboratory code of the certificate, if it names one.</param>
        public Boolean TryGetAccreditationOnDay(String                                   ItemType,
                                                DateOnly                                 IssueDate,
                                                [NotNullWhen(true)] out Accreditation?   Accreditation,
                                                String?                                  Code   = null)
        {

            Accreditation = Accreditations.FirstOrDefault(accreditation => accreditation.CoversDay(ItemType, IssueDate) &&
                                                                            (Code is null || String.Equals(accreditation.Number, Code, StringComparison.OrdinalIgnoreCase)));

            return Accreditation is not null;

        }

        #endregion


        #region Status events

        private readonly Lock                                                   statusEventsLock  = new ();
        private          OnCalibrationLaboratoryAdminStatusChangedDelegate?  onAdminStatusChanged;
        private          OnCalibrationLaboratoryStatusChangedDelegate?       onStatusChanged;

        /// <summary>
        /// An event fired whenever the admin status changed.
        /// </summary>
        public event OnCalibrationLaboratoryAdminStatusChangedDelegate? OnAdminStatusChanged
        {
            add    { lock (statusEventsLock) { onAdminStatusChanged += value; ListenToAdminStatus(onAdminStatusChanged is not null); } }
            remove { lock (statusEventsLock) { onAdminStatusChanged -= value; ListenToAdminStatus(onAdminStatusChanged is not null); } }
        }

        /// <summary>
        /// An event fired whenever the status changed.
        /// </summary>
        public event OnCalibrationLaboratoryStatusChangedDelegate? OnStatusChanged
        {
            add    { lock (statusEventsLock) { onStatusChanged += value; ListenToStatus(onStatusChanged is not null); } }
            remove { lock (statusEventsLock) { onStatusChanged -= value; ListenToStatus(onStatusChanged is not null); } }
        }

        /// <inheritdoc/>
        protected override async Task OnAdminStatusScheduleChanged(DateTimeOffset                                        Timestamp,
                                                                   EventTracking_Id                                      EventTrackingId,
                                                                   Timestamped<CalibrationLaboratoryAdminStatusType>  NewStatus,
                                                                   Timestamped<CalibrationLaboratoryAdminStatusType>  OldStatus,
                                                                   Context?                                              DataSource)
        {
            var onAdminStatusChanged = this.onAdminStatusChanged;
            if (onAdminStatusChanged is not null)
                await onAdminStatusChanged(Timestamp, EventTrackingId, this, OldStatus, NewStatus, DataSource);
        }

        /// <inheritdoc/>
        protected override async Task OnStatusScheduleChanged(DateTimeOffset                                   Timestamp,
                                                              EventTracking_Id                                 EventTrackingId,
                                                              Timestamped<CalibrationLaboratoryStatusType>  NewStatus,
                                                              Timestamped<CalibrationLaboratoryStatusType>  OldStatus,
                                                              Context?                                         DataSource)
        {
            var onStatusChanged = this.onStatusChanged;
            if (onStatusChanged is not null)
                await onStatusChanged(Timestamp, EventTrackingId, this, OldStatus, NewStatus, DataSource);
        }

        #endregion


        #region (protected override) ContentJSON()

        /// <inheritdoc/>
        protected override JObject ContentJSON()

            => ToJSON(Embedded: true);

        #endregion

        #region (private static) TryParseAccreditations(JSON, Id, out Accreditations, out ErrorResponse)

        /// <summary>
        /// Its accreditations as the content holds them (SPECIFICATION.md 2, Written forms): each as written, ordered by
        /// their accreditation body, then their number, ordinally. Written again, another order would be another text than
        /// the one hashed. One given twice the constructor refuses.
        /// </summary>
        private static Boolean TryParseAccreditations(JObject                           JSON,
                                                      CalibrationLaboratory_Id          Id,
                                                      out ImmutableArray<Accreditation> Accreditations,
                                                      [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (!POIJSON.TryParseObjects<Accreditation>(JSON,
                                                        PropertyKeys.Accreditations,
                                                        "accreditation",
                                                        Accreditation.TryParse,
                                                        out Accreditations,
                                                        out ErrorResponse))
            {
                return false;
            }

            for (var index = 1; index < Accreditations.Length; index++)
                if (Accreditation.OrderOf(Accreditations[index - 1], Accreditations[index]) > 0)
                {
                    ErrorResponse = $"The accreditations of the calibration laboratory '{Id}' are written in the ordinal order of their accreditation body, then their number!";
                    return false;
                }

            return true;

        }

        #endregion

        #region (static) TryParse(JSON, out CalibrationLaboratory, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON representation of a calibration laboratory.
        /// </summary>
        /// <param name="JSON">The JSON to parse.</param>
        /// <param name="CalibrationLaboratory">The parsed calibration laboratory.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JObject                                             JSON,
                                       [NotNullWhen(true)]  out CalibrationLaboratory?  CalibrationLaboratory,
                                       [NotNullWhen(false)] out String?                    ErrorResponse)
        {

            CalibrationLaboratory = null;

            try
            {

                if (!JSON.ParseMandatory(BasePropertyKeys.Id,
                                         "calibration laboratory identification",
                                         CalibrationLaboratory_Id.TryParse,
                                         out CalibrationLaboratory_Id id,
                                         out ErrorResponse))
                {
                    return false;
                }

                if (JSON[BasePropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of the calibration laboratory '{id}' must be '{JSONLDContext}'!";
                    return false;
                }

                if (!POIJSON.TryParseI18N   (JSON, BasePropertyKeys.Name,            "laboratory name",                 out var name,         out ErrorResponse) ||
                    !POIJSON.TryParseI18N   (JSON, BasePropertyKeys.Description,     "laboratory description",          out var description,  out ErrorResponse) ||
                    !POIJSON.TryParseString (JSON, BasePropertyKeys.DataSource,      "data source",               out var dataSource,   out ErrorResponse))
                {
                    return false;
                }

                if (!POIJSON.TryParseContact(JSON,
                                             out var logo,
                                             out var address,
                                             out var geoLocation,
                                             out var telephone,
                                             out var eMailAddress,
                                             out var homepage,
                                             out var hotline,
                                             out var termsAndConditions,
                                             out var dataLicenses,
                                             out ErrorResponse))
                {
                    return false;
                }

                if (!TryParseAccreditations(JSON, id, out var accreditations, out ErrorResponse))
                    return false;

                if (!POIPartyKeys.TryParse(JSON, out var signingKeys, out var identityKeys, out ErrorResponse))
                    return false;

                if (!POIEntityMetadata.TryParse(JSON,
                                                out var created,
                                                out var lastChange,
                                                out var customData,
                                                out ErrorResponse))
                {
                    return false;
                }

                CalibrationLaboratory = new CalibrationLaboratory(id,
                                                                        name,
                                                                        description,
                                                                        logo,
                                                                        address,
                                                                        geoLocation,
                                                                        telephone,
                                                                        eMailAddress,
                                                                        homepage,
                                                                        hotline,
                                                                        termsAndConditions,
                                                                        dataLicenses,
                                                                        accreditations,
                                                                        IdentityKeys:  identityKeys,
                                                                        SigningKeys:   signingKeys,
                                                                        DataSource:    dataSource,
                                                                        Created:       created,
                                                                        LastChange:    lastChange,
                                                                        CustomData:    customData);

                if (!TryCheckETagsOf(JSON, CalibrationLaboratory, out ErrorResponse))
                {
                    CalibrationLaboratory = null;
                    return false;
                }

                ErrorResponse = null;
                return true;

            }
            catch (Exception e)
            {
                CalibrationLaboratory  = null;
                ErrorResponse             = "The given JSON representation of a calibration laboratory is invalid: " + e.Message;
                return false;
            }

        }

        #endregion

        #region ToJSON(Embedded = false, ...)

        /// <summary>
        /// Return the JSON representation of this calibration laboratory; embedded, as its roaming network embeds it.
        /// </summary>
        /// <param name="Embedded">Whether this data structure is embedded into another data structure.</param>
        /// <param name="IncludeETags">Whether to include its ETags, which describe its content as its parent embeds it (ContentETag(…)), irrespective of the view options.</param>
        /// <param name="ETagDigestEncoding">The encoding of the digests of its ETags, Base64 by default.</param>
        /// <param name="IncludeChildArrays">Without meaning: a calibration laboratory embeds no child arrays; as of the other parties.</param>
        /// <param name="CustomCalibrationLaboratorySerializer">A delegate to serialize custom calibration laboratory JSON objects.</param>
        public JObject ToJSON(Boolean                                                     Embedded                                   = false,
                              Boolean                                                     IncludeETags                               = false,
                              ETagDigestEncoding?                                         ETagDigestEncoding                         = null,
                              Boolean                                                     IncludeChildArrays                         = true,
                              CustomJObjectSerializerDelegate<CalibrationLaboratory>?  CustomCalibrationLaboratorySerializer   = null)
        {

            var json = new JObject(
                           new JProperty(BasePropertyKeys.Id,  Id.ToString())
                       );

            if (!Embedded)
                json.Add(BasePropertyKeys.Context,                      JSONLDContext);

            if (Name.IsNotNullOrEmpty())
                json.Add(BasePropertyKeys.Name,                         Name.ToJSON());

            if (Description.IsNotNullOrEmpty())
                json.Add(BasePropertyKeys.Description,                  Description.ToJSON());

            if (DataSource is not null)
                json.Add(BasePropertyKeys.DataSource,                   DataSource);

            // No data licenses, no property: as the roaming network and the charging station operators write them.
            if (DataLicenses.Length > 0)
                json.Add(BasePropertyKeys.DataLicenses,                 DataLicenses.ToPOIJSON());

            if (Address is not null)
                json.Add(PropertyKeys.Address,                          Address.ToJSON(Embedded: true));

            if (Logo.HasValue)
                json.Add(PropertyKeys.Logos,                            new JArray(new JObject(new JProperty(PropertyKeys.LogoURI, Logo.Value.ToString()))));

            if (GeoLocation.HasValue)
                json.Add(PropertyKeys.GeoLocation,                      POIJSON.GeoCoordinateJSON(GeoLocation.Value));

            if (Telephone.HasValue)
                json.Add(PropertyKeys.Telephone,                        Telephone.Value.ToString());

            if (EMailAddress is not null)
                json.Add(PropertyKeys.EMailAddress,                     EMailAddress.ToString());

            if (Homepage.HasValue)
                json.Add(PropertyKeys.Homepage,                         Homepage.Value.ToString());

            if (HotlinePhoneNumber.HasValue)
                json.Add(PropertyKeys.HotlinePhoneNumber,               HotlinePhoneNumber.Value.ToString());

            if (TermsAndConditionsURL.HasValue)
                json.Add(PropertyKeys.TermsAndConditions,               TermsAndConditionsURL.Value.ToString());

            if (Accreditations.Length > 0)
                json.Add(PropertyKeys.Accreditations,                   new JArray(Accreditations.Select(accreditation => accreditation.ToJSON())));

            if (SigningKeys.Length > 0)
                json.Add(PropertyKeys.SigningKeys,                      new JArray(SigningKeys. Select(key => key.ToJSON(Embedded: true))));

            if (IdentityKeys.Length > 0)
                json.Add(PropertyKeys.IdentityKeys,                     new JArray(IdentityKeys.Select(key => key.ToJSON(Embedded: true))));

            POIEntityMetadata.AddTo(json, Created, LastChangeDate, CustomData);

            if (ETagsProperty(IncludeETags, ETagDigestEncoding) is JProperty eTags)
                json.Add(eTags);

            return CustomCalibrationLaboratorySerializer is not null
                       ? CustomCalibrationLaboratorySerializer(this, json)
                       : json;

        }

        #endregion


        #region (static) TryParse(CBOR, out CalibrationLaboratory, out ErrorResponse)

        /// <summary>
        /// Try to parse the given CBOR representation of a calibration laboratory: the keys and values of its
        /// JSON representation, see ToCBOR().
        /// </summary>
        /// <param name="CBOR">The CBOR to parse.</param>
        /// <param name="CalibrationLaboratory">The parsed calibration laboratory.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(CBORValue                                                   CBOR,
                                       [NotNullWhen(true)]  out CalibrationLaboratory?  CalibrationLaboratory,
                                       [NotNullWhen(false)] out String?                            ErrorResponse)
        {

            CalibrationLaboratory = null;

            try
            {

                if (CBOR.Kind != CBORValueKind.Map)
                {
                    ErrorResponse = "The CBOR representation of a calibration laboratory must be a map!";
                    return false;
                }

                if (!CBOR.ParseMandatory(BasePropertyKeys.Id,
                                         "calibration laboratory identification",
                                         CalibrationLaboratory_Id.TryParse,
                                         out CalibrationLaboratory_Id id,
                                         out ErrorResponse))
                {
                    return false;
                }

                if (CBOR.TryGetValue(CBORValue.FromText(BasePropertyKeys.Context), out var contextCBOR) &&
                    !(contextCBOR.TryGetText(out var context) && context == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of the calibration laboratory '{id}' must be '{JSONLDContext}'!";
                    return false;
                }

                CBOR.ParseOptional    (BasePropertyKeys.Name,         "laboratory name",         I18NString.TryParse, out I18NString? name,         out ErrorResponse);
                if (ErrorResponse is not null)
                    return false;

                CBOR.ParseOptional    (BasePropertyKeys.Description,  "laboratory description",  I18NString.TryParse, out I18NString? description,  out ErrorResponse);
                if (ErrorResponse is not null)
                    return false;

                CBOR.ParseOptionalText(BasePropertyKeys.DataSource,   "data source",                                    out var         dataSource,   out ErrorResponse);
                if (ErrorResponse is not null)
                    return false;

                // What has no CBOR representation of its own is read as its JSON, with the parsers of the JSON
                // representation: the contact data and the data licenses, its accreditations, the keys and the
                // metadata.
                var json = new JObject();

                foreach (var key in new[] { PropertyKeys.Logos,
                                            PropertyKeys.Address,
                                            PropertyKeys.GeoLocation,
                                            PropertyKeys.Telephone,
                                            PropertyKeys.EMailAddress,
                                            PropertyKeys.Homepage,
                                            PropertyKeys.HotlinePhoneNumber,
                                            PropertyKeys.TermsAndConditions,
                                            PropertyKeys.Accreditations,
                                            BasePropertyKeys.DataLicenses,
                                            BasePropertyKeys.DataLicenseIds,
                                            PropertyKeys.SigningKeys,
                                            PropertyKeys.IdentityKeys,
                                            BasePropertyKeys.Created,
                                            BasePropertyKeys.LastChange,
                                            BasePropertyKeys.CustomData })
                {
                    if (CBOR.TryGetValue(CBORValue.FromText(key), out var value))
                        json.Add(key, CBORJSON.ToJSON(value));
                }

                if (!POIJSON.TryParseContact(json,
                                             out var logo,
                                             out var address,
                                             out var geoLocation,
                                             out var telephone,
                                             out var eMailAddress,
                                             out var homepage,
                                             out var hotline,
                                             out var termsAndConditions,
                                             out var dataLicenses,
                                             out ErrorResponse))
                {
                    return false;
                }

                if (!TryParseAccreditations(json, id, out var accreditations, out ErrorResponse))
                    return false;

                if (!POIPartyKeys.TryParse(json, out var signingKeys, out var identityKeys, out ErrorResponse))
                    return false;

                if (!POIEntityMetadata.TryParse(json,
                                                out var created,
                                                out var lastChange,
                                                out var customData,
                                                out ErrorResponse))
                {
                    return false;
                }

                CalibrationLaboratory = new CalibrationLaboratory(id,
                                                                                        name,
                                                                                        description,
                                                                                        logo,
                                                                                        address,
                                                                                        geoLocation,
                                                                                        telephone,
                                                                                        eMailAddress,
                                                                                        homepage,
                                                                                        hotline,
                                                                                        termsAndConditions,
                                                                                        dataLicenses,
                                                                                        accreditations,
                                                                                        IdentityKeys:  identityKeys,
                                                                                        SigningKeys:   signingKeys,
                                                                                        DataSource:    dataSource,
                                                                                        Created:       created,
                                                                                        LastChange:    lastChange,
                                                                                        CustomData:    customData);

                if (!TryCheckETagsOf(CBOR, CalibrationLaboratory, out ErrorResponse))
                {
                    CalibrationLaboratory = null;
                    return false;
                }

                ErrorResponse = null;
                return true;

            }
            catch (Exception e)
            {
                CalibrationLaboratory  = null;
                ErrorResponse                     = "The given CBOR representation of a calibration laboratory is invalid: " + e.Message;
                return false;
            }

        }

        #endregion

        #region ToCBOR(Embedded = false, ...)

        /// <summary>
        /// Return the CBOR representation of this calibration laboratory: the keys and values of its JSON representation.
        /// </summary>
        /// <param name="Embedded">Whether this data structure is embedded into another data structure.</param>
        /// <param name="IncludeETags">Whether to include its ETags, which describe its content as its parent embeds it (ContentETag(…)), irrespective of the view options.</param>
        /// <param name="CustomCalibrationLaboratorySerializer">A delegate to serialize custom calibration laboratory CBOR maps.</param>
        public CBORValue ToCBOR(Boolean                                                          Embedded                                           = false,
                                Boolean                                                          IncludeETags                                       = false,
                                CustomCBORSerializerDelegate<CalibrationLaboratory>?  CustomCalibrationLaboratorySerializer   = null)
        {

            var cbor = new CBORMap {
                           { CBORValue.FromText(BasePropertyKeys.Id),                    CBORValue.FromText(Id.ToString()) }
                       };

            if (!Embedded)
                cbor.Add(CBORValue.FromText(BasePropertyKeys.Context),                   CBORValue.FromText(JSONLDContext));

            if (Name.IsNotNullOrEmpty())
                cbor.Add(CBORValue.FromText(BasePropertyKeys.Name),                      Name.       ToCBOR());

            if (Description.IsNotNullOrEmpty())
                cbor.Add(CBORValue.FromText(BasePropertyKeys.Description),               Description.ToCBOR());

            if (DataSource is not null)
                cbor.Add(CBORValue.FromText(BasePropertyKeys.DataSource),                CBORValue.FromText(DataSource));

            if (DataLicenses.Length > 0)
                cbor.Add(CBORValue.FromText(BasePropertyKeys.DataLicenses),              DataLicenses.ToPOICBOR());

            // The address, the geo location, the accreditations and the keys have no CBOR representation of their own: they are
            // written as the keys and values of their JSON representation.
            if (Address is not null)
                cbor.Add(CBORValue.FromText(PropertyKeys.Address),                       CBORJSON.ToCBOR(Address.ToJSON(Embedded: true)));

            if (Logo.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.Logos),
                         CBORValue.FromArray(new CBORMap {
                             { CBORValue.FromText(PropertyKeys.LogoURI),                         CBORValue.FromText(Logo.Value.ToString()) }
                         }));

            if (GeoLocation.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.GeoLocation),                   CBORJSON.ToCBOR(POIJSON.GeoCoordinateJSON(GeoLocation.Value)));

            if (Telephone.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.Telephone),                     CBORValue.FromText(Telephone.Value.ToString()));

            if (EMailAddress is not null)
                cbor.Add(CBORValue.FromText(PropertyKeys.EMailAddress),                  CBORValue.FromText(EMailAddress.ToString()));

            if (Homepage.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.Homepage),                      CBORValue.FromText(Homepage.Value.ToString()));

            if (HotlinePhoneNumber.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.HotlinePhoneNumber),            CBORValue.FromText(HotlinePhoneNumber.Value.ToString()));

            if (TermsAndConditionsURL.HasValue)
                cbor.Add(CBORValue.FromText(PropertyKeys.TermsAndConditions),            CBORValue.FromText(TermsAndConditionsURL.Value.ToString()));

            if (Accreditations.Length > 0)
                cbor.Add(CBORValue.FromText(PropertyKeys.Accreditations),
                         CBORValue.FromArray(Accreditations.Select(accreditation => CBORJSON.ToCBOR(accreditation.ToJSON()))));

            if (SigningKeys.Length > 0)
                cbor.Add(CBORValue.FromText(PropertyKeys.SigningKeys),
                         CBORValue.FromArray(SigningKeys. Select(key => CBORJSON.ToCBOR(key.ToJSON(Embedded: true)))));

            if (IdentityKeys.Length > 0)
                cbor.Add(CBORValue.FromText(PropertyKeys.IdentityKeys),
                         CBORValue.FromArray(IdentityKeys.Select(key => CBORJSON.ToCBOR(key.ToJSON(Embedded: true)))));

            // Always part of the content, as in the JSON representation; custom data is JSON.
            cbor.Add(CBORValue.FromText(BasePropertyKeys.Created),                       CBORValue.FromText(Created.       ToISO8601()));
            cbor.Add(CBORValue.FromText(BasePropertyKeys.LastChange),                    CBORValue.FromText(LastChangeDate.ToISO8601()));

            if (CustomData.HasValues)
                cbor.Add(CBORValue.FromText(BasePropertyKeys.CustomData),                CBORJSON.ToCBOR(CustomData.ToJObject()));

            AddETagsTo(cbor, IncludeETags);

            return CustomCalibrationLaboratorySerializer is not null
                       ? CustomCalibrationLaboratorySerializer(this, cbor)
                       : cbor;

        }

        #endregion


        #region Operator overloading, IEquatable, IComparable

        /// <summary>
        /// Compares two calibration laboratories for equality by their identifications.
        /// </summary>
        public static Boolean operator == (CalibrationLaboratory? Laboratory1, CalibrationLaboratory? Laboratory2)

            => ReferenceEquals(Laboratory1, Laboratory2) ||
               (Laboratory1 is not null && Laboratory1.Equals(Laboratory2));

        /// <summary>
        /// Compares two calibration laboratories for inequality by their identifications.
        /// </summary>
        public static Boolean operator != (CalibrationLaboratory? Laboratory1, CalibrationLaboratory? Laboratory2)

            => !(Laboratory1 == Laboratory2);

        /// <inheritdoc/>
        public override Int32 CompareTo(Object? Object)

            => Object is CalibrationLaboratory laboratory
                   ? CompareTo(laboratory)
                   : throw new ArgumentException("The given object is not a calibration laboratory!", nameof(Object));

        /// <inheritdoc/>
        public Int32 CompareTo(CalibrationLaboratory? CalibrationLaboratory)

            => CalibrationLaboratory is null
                   ? throw new ArgumentNullException(nameof(CalibrationLaboratory), "The given calibration laboratory must not be null!")
                   : Id.CompareTo(CalibrationLaboratory.Id);

        /// <inheritdoc/>
        public override Boolean Equals(Object? Object)

            => Object is CalibrationLaboratory laboratory &&
               Equals(laboratory);

        /// <inheritdoc/>
        public Boolean Equals(CalibrationLaboratory? CalibrationLaboratory)

            => CalibrationLaboratory is not null &&
               Id.Equals(CalibrationLaboratory.Id);

        /// <inheritdoc/>
        public override Int32 GetHashCode()

            => Id.GetHashCode();

        /// <inheritdoc/>
        public override String ToString()

            => Id.ToString();

        #endregion

    }

}

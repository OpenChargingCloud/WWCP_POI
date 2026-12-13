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
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Illias.Votes;
using org.GraphDefined.Vanaheimr.Styx.Arrows;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Hermod.Mail;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Extension methods for charging station operators.
    /// </summary>
    public static class IChargingStationOperatorExtensions
    {

        #region ToJSON(this ChargingStationOperators, Skip = null, Take = null, Embedded = false, ...)

        /// <summary>
        /// Return a JSON representation for the given enumeration of charging station operators.
        /// </summary>
        /// <param name="ChargingStationOperators">An enumeration of charging station operators.</param>
        /// <param name="Skip">The optional number of charging station operators to skip.</param>
        /// <param name="Take">The optional number of charging station operators to return.</param>
        /// <param name="Embedded">Whether this data is embedded into another data structure, e.g. into a roaming network.</param>
        public static JArray ToJSON(this IEnumerable<ChargingStationOperator>                  ChargingStationOperators,
                                    UInt64?                                                    Skip                                      = null,
                                    UInt64?                                                    Take                                      = null,
                                    Boolean                                                    Embedded                                  = false,
                                    InfoStatus                                                 ExpandChargingPoolIds                     = InfoStatus.ShowIdOnly,
                                    InfoStatus                                                 ExpandChargingStationIds                  = InfoStatus.ShowIdOnly,
                                    InfoStatus                                                 ExpandEVSEIds                             = InfoStatus.ShowIdOnly,
                                    InfoStatus                                                 ExpandBrandIds                            = InfoStatus.ShowIdOnly,
                                    InfoStatus                                                 ExpandDataLicenses                        = InfoStatus.Expanded,
                                    CustomJObjectSerializerDelegate<ChargingStationOperator>?  CustomChargingStationOperatorSerializer   = null)
                                    //CustomJObjectSerializerDelegate<ChargingPool>?             CustomChargingPoolSerializer              = null,
                                    //CustomJObjectSerializerDelegate<ChargingStation>?          CustomChargingStationSerializer           = null,
                                    //CustomJObjectSerializerDelegate<EVSE>?                     CustomEVSESerializer                      = null)


            => ChargingStationOperators?.Any() == true

                   ? new JArray(

                         ChargingStationOperators.
                             Where          (cso => cso is not null).
                             OrderBy        (cso => cso.Id).
                             SkipTakeFilter (Skip, Take).
                             SafeSelect     (cso => cso.ToJSON(Embedded,
                                                               ExpandChargingPoolIds,
                                                               ExpandChargingStationIds,
                                                               ExpandEVSEIds,
                                                               ExpandBrandIds,
                                                               ExpandDataLicenses,
                                                               CustomChargingStationOperatorSerializer: CustomChargingStationOperatorSerializer
                                                               //CustomChargingPoolSerializer,
                                                               //CustomChargingStationSerializer,
                                                               //CustomEVSESerializer
                                 )).
                             Where          (cso => cso is not null)

                     )

                   : [];

        #endregion


        #region ToJSON(this ChargingStationOperatorAdminStatus, Skip = null, Take = null, HistorySize = 1)

        public static JObject ToJSON(this IEnumerable<KeyValuePair<ChargingStationOperator_Id, IEnumerable<Timestamped<ChargingStationOperatorAdminStatusType>>>>  ChargingStationOperatorAdminStatus,
                                     UInt64?                                                                                                                        Skip         = null,
                                     UInt64?                                                                                                                        Take         = null,
                                     UInt64?                                                                                                                        HistorySize  = 1)

        {

            #region Initial checks

            if (ChargingStationOperatorAdminStatus is null || !ChargingStationOperatorAdminStatus.Any())
                return new JObject();

            var _ChargingStationOperatorAdminStatus = new Dictionary<ChargingStationOperator_Id, IEnumerable<Timestamped<ChargingStationOperatorAdminStatusType>>>();

            #endregion

            #region Maybe there are duplicate ChargingStationOperator identifications in the enumeration... take the newest one!

            foreach (var csostatus in Take.HasValue ? ChargingStationOperatorAdminStatus.Skip(Skip).Take(Take)
                                                    : ChargingStationOperatorAdminStatus.Skip(Skip))
            {

                if (!_ChargingStationOperatorAdminStatus.ContainsKey(csostatus.Key))
                    _ChargingStationOperatorAdminStatus.Add(csostatus.Key, csostatus.Value);

                else if (csostatus.Value.FirstOrDefault().Timestamp > _ChargingStationOperatorAdminStatus[csostatus.Key].FirstOrDefault().Timestamp)
                    _ChargingStationOperatorAdminStatus[csostatus.Key] = csostatus.Value;

            }

            #endregion

            return _ChargingStationOperatorAdminStatus.Count == 0

                   ? new JObject()

                   : new JObject(_ChargingStationOperatorAdminStatus.
                                     SafeSelect(statuslist => new JProperty(statuslist.Key.ToString(),
                                                                  new JObject(statuslist.Value.

                                                                              // Will filter multiple cso status having the exact same ISO 8601 timestamp!
                                                                              GroupBy          (tsv   => tsv.  Timestamp.ToISO8601()).
                                                                              Select           (group => group.First()).

                                                                              OrderByDescending(tsv   => tsv.Timestamp).
                                                                              Take             (HistorySize).
                                                                              Select           (tsv   => new JProperty(tsv.Timestamp.ToISO8601(),
                                                                                                                       tsv.Value.    ToString())))

                                                              )));

        }

        #endregion

        #region ToJSON(this ChargingStationOperatorStatus,      Skip = null, Take = null, HistorySize = 1)

        public static JObject ToJSON(this IEnumerable<KeyValuePair<ChargingStationOperator_Id, IEnumerable<Timestamped<ChargingStationOperatorStatusType>>>>  ChargingStationOperatorStatus,
                                     UInt64?                                                                                                                   Skip         = null,
                                     UInt64?                                                                                                                   Take         = null,
                                     UInt64?                                                                                                                   HistorySize  = 1)

        {

            #region Initial checks

            if (ChargingStationOperatorStatus is null || !ChargingStationOperatorStatus.Any())
                return new JObject();

            var _ChargingStationOperatorStatus = new Dictionary<ChargingStationOperator_Id, IEnumerable<Timestamped<ChargingStationOperatorStatusType>>>();

            #endregion

            #region Maybe there are duplicate ChargingStationOperator identifications in the enumeration... take the newest one!

            foreach (var csostatus in Take.HasValue ? ChargingStationOperatorStatus.Skip(Skip).Take(Take)
                                                    : ChargingStationOperatorStatus.Skip(Skip))
            {

                if (!_ChargingStationOperatorStatus.ContainsKey(csostatus.Key))
                    _ChargingStationOperatorStatus.Add(csostatus.Key, csostatus.Value);

                else if (csostatus.Value.FirstOrDefault().Timestamp > _ChargingStationOperatorStatus[csostatus.Key].FirstOrDefault().Timestamp)
                    _ChargingStationOperatorStatus[csostatus.Key] = csostatus.Value;

            }

            #endregion

            return _ChargingStationOperatorStatus.Count == 0

                   ? new JObject()

                   : new JObject(_ChargingStationOperatorStatus.
                                     SafeSelect(statuslist => new JProperty(statuslist.Key.ToString(),
                                                                  new JObject(statuslist.Value.

                                                                              // Will filter multiple cso status having the exact same ISO 8601 timestamp!
                                                                              GroupBy          (tsv   => tsv.  Timestamp.ToISO8601()).
                                                                              Select           (group => group.First()).

                                                                              OrderByDescending(tsv   => tsv.Timestamp).
                                                                              Take             (HistorySize).
                                                                              Select           (tsv   => new JProperty(tsv.Timestamp.ToISO8601(),
                                                                                                                       tsv.Value.    ToString())))

                                                              )));

        }

        #endregion

    }


    /// <summary>
    /// The Charging Station Operator (CSO) is responsible for operating charging pools,
    /// charging stations and EVSEs (power connectors), but is not neccessarily also the
    /// owner of all these devices.
    /// The Charging Station Operator delivers the locations, characteristics and real-time
    /// status information of its charging pools/-stations and EVSEs as Linked
    /// Open Data (LOD) to e-mobility service providers, navigation service
    /// providers and the public. For these delivered services (energy, parking, etc.) the
    /// operator will either be payed directly by the ev driver or by a contracted
    /// e-mobility service provider. The required pricing information can either be public
    /// information or part of B2B contracts.
    /// </summary>
    public sealed partial class ChargingStationOperator : AImmutableEMobilityEntity<ChargingStationOperator_Id,
                                                                                    ChargingStationOperatorAdminStatusType,
                                                                                    ChargingStationOperatorStatusType>,
                                                          IPOIParty
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String  JSONLDContext                                               = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/chargingStationOperator/v1";


        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of its address.
            /// </summary>
            public const String  Address                     = "address";

            /// <summary>
            /// The property of its logos.
            /// </summary>
            public const String  Logos                       = "logos";

            /// <summary>
            /// The property of the URI of one of its logos.
            /// </summary>
            public const String  LogoURI                     = "uri";

            /// <summary>
            /// The property of its geographical location.
            /// </summary>
            public const String  GeoLocation                 = "geoLocation";

            /// <summary>
            /// The property of its telephone number.
            /// </summary>
            public const String  Telephone                   = "telephone";

            /// <summary>
            /// The property of its e-mail address.
            /// </summary>
            public const String  EMailAddress                = "eMailAddress";

            /// <summary>
            /// The property of its homepage.
            /// </summary>
            public const String  Homepage                    = "homepage";

            /// <summary>
            /// The property of its hotline phone number.
            /// </summary>
            public const String  HotlinePhoneNumber          = "hotline";

            /// <summary>
            /// The property of the URL of its terms and conditions.
            /// </summary>
            public const String  TermsAndConditions          = "termsAndConditions";

            /// <summary>
            /// The property of the URL of its web payment page - not the URL in the dynamic QR code of a charging station,
            /// see WebPaymentURL.
            /// </summary>
            public const String  WebPaymentURL               = "webPaymentURL";

            /// <summary>
            /// The property of its merchant at a GNU Taler merchant backend (concepts/EVTaler.md).
            /// </summary>
            public const String  EVTaler                     = "evTaler";

            /// <summary>
            /// The property of its brands.
            /// </summary>
            public const String  Brands                      = "brands";

            /// <summary>
            /// The property of the identifications of its brands.
            /// </summary>
            public const String  BrandIds                    = "brandIds";

            /// <summary>
            /// The property of its charging tariffs.
            /// </summary>
            public const String  ChargingTariffs             = "chargingTariffs";

            /// <summary>
            /// The property of the identifications of its charging tariffs.
            /// </summary>
            public const String  ChargingTariffIds           = "chargingTariffIds";

            /// <summary>
            /// The property of its charging pools.
            /// </summary>
            public const String  ChargingPools               = "chargingPools";

            /// <summary>
            /// The property of the identifications of its charging pools.
            /// </summary>
            public const String  ChargingPoolIds             = "chargingPoolIds";

            /// <summary>
            /// The property of its EVSE templates.
            /// </summary>
            public const String  EVSETemplates               = "EVSETemplates";

            /// <summary>
            /// The property of the identifications of its EVSE templates.
            /// </summary>
            public const String  EVSETemplateIds             = "EVSETemplateIds";

            /// <summary>
            /// The property of its charging station templates.
            /// </summary>
            public const String  ChargingStationTemplates    = "chargingStationTemplates";

            /// <summary>
            /// The property of the identifications of its charging station templates.
            /// </summary>
            public const String  ChargingStationTemplateIds  = "chargingStationTemplateIds";

            /// <summary>
            /// The property of its charging pool templates.
            /// </summary>
            public const String  ChargingPoolTemplates       = "chargingPoolTemplates";

            /// <summary>
            /// The property of the identifications of its charging pool templates.
            /// </summary>
            public const String  ChargingPoolTemplateIds     = "chargingPoolTemplateIds";

            /// <summary>
            /// The property of its charging tariff templates.
            /// </summary>
            public const String  ChargingTariffTemplates     = "chargingTariffTemplates";

            /// <summary>
            /// The property of the identifications of its charging tariff templates.
            /// </summary>
            public const String  ChargingTariffTemplateIds   = "chargingTariffTemplateIds";

            /// <summary>
            /// The property of its energy meter templates.
            /// </summary>
            public const String  EnergyMeterTemplates        = "energyMeterTemplates";

            /// <summary>
            /// The property of the identifications of its energy meter templates.
            /// </summary>
            public const String  EnergyMeterTemplateIds      = "energyMeterTemplateIds";

            /// <summary>
            /// The property of its EVSE groups.
            /// </summary>
            public const String  EVSEGroups                  = "EVSEGroups";

            /// <summary>
            /// The property of the identifications of its EVSE groups.
            /// </summary>
            public const String  EVSEGroupIds                = "EVSEGroupIds";

            /// <summary>
            /// The property of its charging station groups.
            /// </summary>
            public const String  ChargingStationGroups       = "chargingStationGroups";

            /// <summary>
            /// The property of the identifications of its charging station groups.
            /// </summary>
            public const String  ChargingStationGroupIds     = "chargingStationGroupIds";

            /// <summary>
            /// The property of its charging pool groups.
            /// </summary>
            public const String  ChargingPoolGroups          = "chargingPoolGroups";

            /// <summary>
            /// The property of the identifications of its charging pool groups.
            /// </summary>
            public const String  ChargingPoolGroupIds        = "chargingPoolGroupIds";

            /// <summary>
            /// The property of its charging tariff groups.
            /// </summary>
            public const String  ChargingTariffGroups        = "chargingTariffGroups";

            /// <summary>
            /// The property of the identifications of its charging tariff groups.
            /// </summary>
            public const String  ChargingTariffGroupIds      = "chargingTariffGroupIds";

            /// <summary>
            /// The property of its energy meter groups.
            /// </summary>
            public const String  EnergyMeterGroups           = "energyMeterGroups";

            /// <summary>
            /// The property of the identifications of its energy meter groups.
            /// </summary>
            public const String  EnergyMeterGroupIds         = "energyMeterGroupIds";

            /// <summary>
            /// The property of its charging tariff offers.
            /// </summary>
            public const String  ChargingTariffOffers        = "chargingTariffOffers";

            /// <summary>
            /// The property of the identifications of its charging tariff offers.
            /// </summary>
            public const String  ChargingTariffOfferIds      = "chargingTariffOfferIds";

            /// <summary>
            /// The property of its parking spaces.
            /// </summary>
            public const String  ParkingSpaces               = "parkingSpaces";

            /// <summary>
            /// The property of the identifications of its parking spaces.
            /// </summary>
            public const String  ParkingSpaceIds             = "parkingSpaceIds";

            /// <summary>
            /// The property of its signing keys, as of every party.
            /// </summary>
            public const String  SigningKeys                 = POIPartyKeys.SigningKeysProperty;

            /// <summary>
            /// The property of its identity keys, as of every party.
            /// </summary>
            public const String  IdentityKeys                = POIPartyKeys.IdentityKeysProperty;

            /// <summary>
            /// The property of the message of an exception its JSON representation ran into.
            /// </summary>
            public const String  Exception                   = "exception";

            /// <summary>
            /// The property of the stack trace of an exception its JSON representation ran into.
            /// </summary>
            public const String  StackTrace                  = "stackTrace";

        }

        #endregion


        #region Logo

        private URL? logo;

        /// <summary>
        /// The logo of this evse operator.
        /// </summary>
        [Optional]
        public URL? Logo
        {

            get
            {
                return logo;
            }


        }

        #endregion

        #region Brands

        /// <summary>
        /// The brands it is a white-label solution for: its own, embedded completely, in the order of their identifications.
        /// Not those of its charging pools, charging stations or EVSEs; every level has brands of its own.
        /// </summary>
        public POICollection<Brand_Id, Brand>  Brands  { get; } = POICollection<Brand_Id, Brand>.Empty;

        #endregion

        #region Address

        private Address? address;

        /// <summary>
        /// The address of the operators headquarter.
        /// </summary>
        [Optional]
        public Address? Address
        {

            get
            {
                return address; //ImmutablePOIValues.Copy(address);
            }


        }

        #endregion

        #region GeoLocation

        private GeoCoordinate? geoLocation;

        /// <summary>
        /// The geographical location of this operator.
        /// </summary>
        [Optional]
        public GeoCoordinate? GeoLocation
        {

            get
            {
                return geoLocation;
            }


        }

        #endregion

        #region Telephone

        private PhoneNumber? telephone;

        /// <summary>
        /// The telephone number of the operator's (sales) office.
        /// </summary>
        [Optional]
        public PhoneNumber? Telephone
        {

            get
            {
                return telephone;
            }


        }

        #endregion

        #region EMailAddress

        private EMailAddress? eMailAddress;

        /// <summary>
        /// The e-mail address of the operator's (sales) office.
        /// </summary>
        [Optional]
        public EMailAddress? EMailAddress
        {

            get
            {
                return eMailAddress;
            }


        }

        #endregion

        #region Homepage

        private URL? homepage;

        /// <summary>
        /// The homepage of this charging station operator.
        /// </summary>
        [Optional]
        public URL? Homepage
        {

            get
            {
                return homepage;
            }


        }

        #endregion

        #region HotlinePhoneNumber

        private PhoneNumber? hotlinePhoneNumber;

        /// <summary>
        /// The telephone number of the Charging Station Operator hotline.
        /// </summary>
        [Optional]
        public PhoneNumber? HotlinePhoneNumber
        {

            get
            {
                return hotlinePhoneNumber;
            }


        }

        #endregion

        #region SigningKeys, IdentityKeys

        /// <inheritdoc/>
        public ImmutableArray<POIPublicKey>  SigningKeys     { get; }

        /// <inheritdoc/>
        public ImmutableArray<POIPublicKey>  IdentityKeys    { get; }

        #endregion

        #region TermsAndConditionsURL

        private URL? termsAndConditionsURL;

        /// <summary>
        /// The optional URL to terms and conditions for charging.
        /// </summary>
        [Optional]
        public URL? TermsAndConditionsURL
        {

            get
            {
                return termsAndConditionsURL;
            }


        }

        #endregion

        #region WebPaymentURL

        /// <summary>
        /// The optional URL of its web payment page: where an EV driver pays for a charging session ad hoc, without a
        /// contract with an e-mobility provider, and starts it - found in these static data, e.g. from a map, before
        /// standing in front of a charging station. Of its charging stations, a charging station's own comes before that
        /// of its charging pool, and that before this one.
        /// </summary>
        /// <remarks>
        /// Not to be confused with the URL a charging station shows in its dynamic QR code, as OCPP 2.1's WebPaymentsCtrlr
        /// makes it: that one is of one EVSE, carries a one-time password and changes every few minutes, and so is never
        /// part of these static data. A page reached by either may lead to the same payment, but only the one reached by
        /// the QR code proves that the EV driver stands in front of that EVSE.
        /// </remarks>
        [Optional]
        public URL? WebPaymentURL { get; }

        #endregion

        #region EVTaler

        /// <summary>
        /// Its merchant at a GNU Taler merchant backend and the exchanges it accepts, when its charging pools may name the
        /// payment option EVTaler (concepts/EVTaler.md, section 4.2). Changed with a signing key that may sign "payments".
        /// </summary>
        [Optional]
        public EVTalerMerchant? EVTaler { get; }

        #endregion

        #region DataLicenses

        /// <summary>
        /// The license(s) of the charging station operator data.
        /// </summary>
        private System.Collections.Immutable.ImmutableArray<DataLicense> immutableDataLicenses = [];
        [Optional]
        public System.Collections.Immutable.ImmutableArray<DataLicense> DataLicenses
            => immutableDataLicenses; //ImmutablePOIValues.CopyItems(immutableDataLicenses);


        #endregion

        #region ChargingPools, ChargingStations, EVSEs

        // Written once by the constructor and only read after it: a dictionary, not an immutable one, which a new version
        // of an operator would build anew all the same and which costs several times as much to build.
        private readonly Dictionary<ChargingStation_Id, ChargingStation>  chargingStationIndex;
        private readonly Dictionary<EVSE_Id,            EVSE>             evseIndex;
        private readonly Dictionary<EnergyMeter_Id,     EnergyMeter>      energyMeterIndex;

        /// <summary>
        /// The given values by their identifications, none given twice: a key given twice is refused even where both values
        /// are equal, as charging stations, EVSEs and energy meters are equal by their identifications alone.
        /// </summary>
        private static Dictionary<TId, TValue> UniqueIndex<TId, TValue>(IEnumerable<TValue>         Values,
                                                                        Func<TValue, TId>           IdOf,
                                                                        String                      Description,
                                                                        ChargingStationOperator_Id  OperatorId)
            where TId : notnull
        {

            var index = Values.TryGetNonEnumeratedCount(out var count)
                            ? new Dictionary<TId, TValue>(count)
                            : new Dictionary<TId, TValue>();

            foreach (var value in Values)
            {

                var id = IdOf(value);

                if (!index.TryAdd(id, value))
                    throw new ArgumentException($"The {Description} '{id}' of the operator '{OperatorId}' must not be given twice!", nameof(ChargingPools));

            }

            return index;

        }

        /// <summary>
        /// The EVSE templates, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<EVSETemplate_Id, EVSETemplate>                        EVSETemplates             { get; } = POICollection<EVSETemplate_Id, EVSETemplate>.Empty;

        /// <summary>
        /// The charging station templates, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingStationTemplate_Id, ChargingStationTemplate>  ChargingStationTemplates  { get; } = POICollection<ChargingStationTemplate_Id, ChargingStationTemplate>.Empty;

        /// <summary>
        /// The charging pool templates, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingPoolTemplate_Id, ChargingPoolTemplate>        ChargingPoolTemplates     { get; } = POICollection<ChargingPoolTemplate_Id, ChargingPoolTemplate>.Empty;

        /// <summary>
        /// The charging tariff templates, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingTariffTemplate_Id, ChargingTariffTemplate>    ChargingTariffTemplates   { get; } = POICollection<ChargingTariffTemplate_Id, ChargingTariffTemplate>.Empty;

        /// <summary>
        /// The templates of the energy meters of its charging pools, charging stations and EVSEs, embedded completely,
        /// in the order of their identifications.
        /// </summary>
        public POICollection<EnergyMeterTemplate_Id, EnergyMeterTemplate>          EnergyMeterTemplates      { get; } = POICollection<EnergyMeterTemplate_Id, EnergyMeterTemplate>.Empty;

        /// <summary>
        /// Its charging tariff offers at its own EVSEs, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingTariffOffer_Id, ChargingTariffOffer>          ChargingTariffOffers      { get; } = POICollection<ChargingTariffOffer_Id, ChargingTariffOffer>.Empty;

        /// <summary>
        /// Try to return the charging tariff offer with the given identification.
        /// </summary>
        public Boolean TryGetChargingTariffOffer(ChargingTariffOffer_Id                                                    ChargingTariffOfferId,
                                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingTariffOffer?  ChargingTariffOffer)

            => ChargingTariffOffers.TryGet(ChargingTariffOfferId, out ChargingTariffOffer);

        /// <summary>
        /// Try to return the EVSE template with the given identification.
        /// </summary>
        public Boolean TryGetEVSETemplate(EVSETemplate_Id                                                    EVSETemplateId,
                                          [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EVSETemplate?  EVSETemplate)

            => EVSETemplates.TryGet(EVSETemplateId, out EVSETemplate);

        /// <summary>
        /// Try to return the charging station template with the given identification.
        /// </summary>
        public Boolean TryGetChargingStationTemplate(ChargingStationTemplate_Id                                                    ChargingStationTemplateId,
                                                     [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingStationTemplate?  ChargingStationTemplate)

            => ChargingStationTemplates.TryGet(ChargingStationTemplateId, out ChargingStationTemplate);

        /// <summary>
        /// Try to return the charging pool template with the given identification.
        /// </summary>
        public Boolean TryGetChargingPoolTemplate(ChargingPoolTemplate_Id                                                    ChargingPoolTemplateId,
                                                  [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingPoolTemplate?  ChargingPoolTemplate)

            => ChargingPoolTemplates.TryGet(ChargingPoolTemplateId, out ChargingPoolTemplate);

        /// <summary>
        /// Try to return the charging tariff template with the given identification.
        /// </summary>
        public Boolean TryGetChargingTariffTemplate(ChargingTariffTemplate_Id                                                    ChargingTariffTemplateId,
                                                    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingTariffTemplate?  ChargingTariffTemplate)

            => ChargingTariffTemplates.TryGet(ChargingTariffTemplateId, out ChargingTariffTemplate);

        /// <summary>
        /// Try to return the energy meter template with the given identification.
        /// </summary>
        public Boolean TryGetEnergyMeterTemplate(EnergyMeterTemplate_Id                                                    EnergyMeterTemplateId,
                                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EnergyMeterTemplate?  EnergyMeterTemplate)

            => EnergyMeterTemplates.TryGet(EnergyMeterTemplateId, out EnergyMeterTemplate);

        /// <summary>
        /// The EVSE groups, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<EVSEGroup_Id, EVSEGroup>  EVSEGroups  { get; } = POICollection<EVSEGroup_Id, EVSEGroup>.Empty;

        /// <summary>
        /// Try to return the EVSEGroup with the given identification.
        /// </summary>
        public Boolean TryGetEVSEGroup(EVSEGroup_Id  EVSEGroupId,
                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EVSEGroup?  EVSEGroup)

            => EVSEGroups.TryGet(EVSEGroupId, out EVSEGroup);

        /// <summary>
        /// The charging station groups, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingStationGroup_Id, ChargingStationGroup>  ChargingStationGroups  { get; } = POICollection<ChargingStationGroup_Id, ChargingStationGroup>.Empty;

        /// <summary>
        /// Try to return the ChargingStationGroup with the given identification.
        /// </summary>
        public Boolean TryGetChargingStationGroup(ChargingStationGroup_Id  ChargingStationGroupId,
                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingStationGroup?  ChargingStationGroup)

            => ChargingStationGroups.TryGet(ChargingStationGroupId, out ChargingStationGroup);

        /// <summary>
        /// The charging pool groups, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingPoolGroup_Id, ChargingPoolGroup>  ChargingPoolGroups  { get; } = POICollection<ChargingPoolGroup_Id, ChargingPoolGroup>.Empty;

        /// <summary>
        /// Try to return the ChargingPoolGroup with the given identification.
        /// </summary>
        public Boolean TryGetChargingPoolGroup(ChargingPoolGroup_Id  ChargingPoolGroupId,
                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingPoolGroup?  ChargingPoolGroup)

            => ChargingPoolGroups.TryGet(ChargingPoolGroupId, out ChargingPoolGroup);

        /// <summary>
        /// The charging tariff groups, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingTariffGroup_Id, ChargingTariffGroup>  ChargingTariffGroups  { get; } = POICollection<ChargingTariffGroup_Id, ChargingTariffGroup>.Empty;

        /// <summary>
        /// Try to return the ChargingTariffGroup with the given identification.
        /// </summary>
        public Boolean TryGetChargingTariffGroup(ChargingTariffGroup_Id  ChargingTariffGroupId,
                                 [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingTariffGroup?  ChargingTariffGroup)

            => ChargingTariffGroups.TryGet(ChargingTariffGroupId, out ChargingTariffGroup);

        /// <summary>
        /// The groups of the energy meters of its charging pools, charging stations and EVSEs, embedded completely,
        /// in the order of their identifications.
        /// </summary>
        public POICollection<EnergyMeterGroup_Id, EnergyMeterGroup>  EnergyMeterGroups  { get; } = POICollection<EnergyMeterGroup_Id, EnergyMeterGroup>.Empty;

        /// <summary>
        /// Try to return the energy meter group with the given identification.
        /// </summary>
        public Boolean TryGetEnergyMeterGroup(EnergyMeterGroup_Id                                                    EnergyMeterGroupId,
                                              [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EnergyMeterGroup?  EnergyMeterGroup)

            => EnergyMeterGroups.TryGet(EnergyMeterGroupId, out EnergyMeterGroup);

        /// <summary>
        /// The parking spaces it defines itself, where no parking operator does: embedded completely, in the order of
        /// their identifications. They are in no parking garage, and have no parking sensors or parking products.
        /// </summary>
        public POICollection<ParkingSpace_Id, ParkingSpace>  ParkingSpaces  { get; } = POICollection<ParkingSpace_Id, ParkingSpace>.Empty;

        /// <summary>
        /// Try to return the parking space it defines with the given identification.
        /// </summary>
        public Boolean TryGetParkingSpace(ParkingSpace_Id  ParkingSpaceId,
                                          [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ParkingSpace?  ParkingSpace)

            => ParkingSpaces.TryGet(ParkingSpaceId, out ParkingSpace);

        /// <summary>
        /// The charging tariffs, embedded completely, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingTariff_Id, ChargingTariff>  ChargingTariffs  { get; } = POICollection<ChargingTariff_Id, ChargingTariff>.Empty;

        /// <summary>
        /// Try to return the charging tariff with the given identification.
        /// </summary>
        public Boolean TryGetChargingTariff(ChargingTariff_Id                                                    ChargingTariffId,
                                            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingTariff?  ChargingTariff)

            => ChargingTariffs.TryGet(ChargingTariffId, out ChargingTariff);

        /// <summary>
        /// The charging pools, embedded completely with their charging stations and EVSEs, in the order of their identifications.
        /// </summary>
        public POICollection<ChargingPool_Id, ChargingPool>  ChargingPools    { get; } = POICollection<ChargingPool_Id, ChargingPool>.Empty;

        /// <summary>
        /// The charging stations of all its charging pools.
        /// </summary>
        public IEnumerable<ChargingStation>                               ChargingStations
            => ChargingPools.SelectMany(chargingPool => chargingPool.ChargingStations);

        /// <summary>
        /// The EVSEs of all its charging pools.
        /// </summary>
        public IEnumerable<EVSE>                                          EVSEs
            => ChargingPools.SelectMany(chargingPool => chargingPool.EVSEs);

        /// <summary>
        /// The energy meters of all its charging pools, their grid connection points, charging stations and EVSEs.
        /// </summary>
        public IEnumerable<EnergyMeter>                                   EnergyMeters
            => ChargingPools.SelectMany(chargingPool => chargingPool.AllEnergyMeters);

        /// <summary>
        /// Try to return the charging pool with the given identification.
        /// </summary>
        public Boolean TryGetChargingPool(ChargingPool_Id                                                 ChargingPoolId,
                                          [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingPool?  ChargingPool)

            => ChargingPools.TryGet(ChargingPoolId, out ChargingPool);

        /// <summary>
        /// Try to return the charging station with the given identification, in any of its charging pools.
        /// </summary>
        public Boolean TryGetChargingStation(ChargingStation_Id                                                    ChargingStationId,
                                             [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChargingStation?  ChargingStation)

            => chargingStationIndex.TryGetValue(ChargingStationId, out ChargingStation);

        /// <summary>
        /// Try to return the EVSE with the given identification, in any of its charging stations.
        /// </summary>
        public Boolean TryGetEVSE(EVSE_Id                                                    EVSEId,
                                  [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EVSE?  EVSE)

            => evseIndex.TryGetValue(EVSEId, out EVSE);

        /// <summary>
        /// Try to return the energy meter with the given identification, anywhere in its charging pools.
        /// </summary>
        public Boolean TryGetEnergyMeter(EnergyMeter_Id                                                    EnergyMeterId,
                                         [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EnergyMeter?  EnergyMeter)

            => energyMeterIndex.TryGetValue(EnergyMeterId, out EnergyMeter);

        /// <summary>
        /// Take the runtime status and internal data of the given previous version of this operator,
        /// and of every charging pool, charging station, EVSE, energy meter, charging tariff and group it had, by their identifications.
        /// The charging pools it kept from an earlier version (see WithKeptChargingPools) have theirs already, with everything
        /// they have, and may be listened to.
        /// </summary>
        internal void ShareRuntimeOfAll(ChargingStationOperator Previous)
        {

            ShareRuntimeOf(Previous);

            foreach (var chargingPool in ChargingPools)
            {

                if (keptChargingPools.Contains(chargingPool))
                    continue;

                if (Previous.TryGetChargingPool(chargingPool.Id, out var previousChargingPool))
                    chargingPool.ShareRuntimeOf(previousChargingPool);

                foreach (var chargingStation in chargingPool.ChargingStations)
                    if (Previous.TryGetChargingStation(chargingStation.Id, out var previousChargingStation))
                        chargingStation.ShareRuntimeOf(previousChargingStation);

                foreach (var evse in chargingPool.EVSEs)
                    if (Previous.TryGetEVSE(evse.Id, out var previousEVSE))
                        evse.ShareRuntimeOf(previousEVSE);

                foreach (var energyMeter in chargingPool.AllEnergyMeters)
                    if (Previous.TryGetEnergyMeter(energyMeter.Id, out var previousEnergyMeter))
                        energyMeter.ShareRuntimeOf(previousEnergyMeter);

            }

            foreach (var chargingTariff in ChargingTariffs)
                if (Previous.TryGetChargingTariff(chargingTariff.Id, out var previousChargingTariff))
                    chargingTariff.ShareRuntimeOf(previousChargingTariff);

            foreach (var evseGroup in EVSEGroups)
                if (Previous.TryGetEVSEGroup(evseGroup.Id, out var previousEVSEGroup))
                    evseGroup.ShareRuntimeOf(previousEVSEGroup);

            foreach (var chargingStationGroup in ChargingStationGroups)
                if (Previous.TryGetChargingStationGroup(chargingStationGroup.Id, out var previousChargingStationGroup))
                    chargingStationGroup.ShareRuntimeOf(previousChargingStationGroup);

            foreach (var chargingPoolGroup in ChargingPoolGroups)
                if (Previous.TryGetChargingPoolGroup(chargingPoolGroup.Id, out var previousChargingPoolGroup))
                    chargingPoolGroup.ShareRuntimeOf(previousChargingPoolGroup);

            foreach (var chargingTariffGroup in ChargingTariffGroups)
                if (Previous.TryGetChargingTariffGroup(chargingTariffGroup.Id, out var previousChargingTariffGroup))
                    chargingTariffGroup.ShareRuntimeOf(previousChargingTariffGroup);

            foreach (var energyMeterGroup in EnergyMeterGroups)
                if (Previous.TryGetEnergyMeterGroup(energyMeterGroup.Id, out var previousEnergyMeterGroup))
                    energyMeterGroup.ShareRuntimeOf(previousEnergyMeterGroup);

            foreach (var chargingTariffOffer in ChargingTariffOffers)
                if (Previous.TryGetChargingTariffOffer(chargingTariffOffer.Id, out var previousChargingTariffOffer))
                    chargingTariffOffer.ShareRuntimeOf(previousChargingTariffOffer);

            foreach (var parkingSpace in ParkingSpaces)
                if (Previous.TryGetParkingSpace(parkingSpace.Id, out var previousParkingSpace))
                    parkingSpace.ShareRuntimeOf(previousParkingSpace);

            StampChangedEffective(Previous);
            ShareRuntimeOfEffective();

        }

        /// <summary>
        /// The charging pools this version kept from an earlier one as they were, with everything they have (see
        /// WithKeptChargingPools): by reference, as another version of a charging pool has the same identification.
        /// </summary>
        private HashSet<ChargingPool> keptChargingPools = NoChargingPoolsKept;

        private static readonly HashSet<ChargingPool> NoChargingPoolsKept = new (ReferenceEqualityComparer.Instance);

        /// <summary>
        /// This charging station operator with the given charging pools of an earlier version in addition to its own, within
        /// a change set: the members of its groups, the groups of its charging tariff offers and its offers not overlapping
        /// are checked after its last change (see InvalidGroupOrOffer()). A change writes and reads again only the charging
        /// pools it changes; the others are kept as they are, with their charging stations and EVSEs, their digests
        /// (SPECIFICATION.md, section 8.7), their runtime status and their listeners.
        /// </summary>
        /// <param name="KeptChargingPools">The charging pools of the earlier version, other than its own.</param>
        /// <param name="KeptFrom">The earlier version: its effective members of the kept charging pools are kept as well, where nothing they are made of changed.</param>
        /// <exception cref="ArgumentException">The charging pools do not fit this operator, e.g. naming an unknown charging tariff.</exception>
        internal ChargingStationOperator WithKeptChargingPools(IReadOnlyCollection<ChargingPool>  KeptChargingPools,
                                                               ChargingStationOperator            KeptFrom)

            => new (false,
                    Id,
                    Name,
                    Description,
                    Logo,
                    Address,
                    GeoLocation,
                    Telephone,
                    EMailAddress,
                    Homepage,
                    HotlinePhoneNumber,
                    TermsAndConditionsURL,
                    DataLicenses,
                    [ .. ChargingPools, .. KeptChargingPools ],
                    ChargingTariffs,
                    EVSEGroups:                EVSEGroups,
                    ChargingStationGroups:     ChargingStationGroups,
                    ChargingPoolGroups:        ChargingPoolGroups,
                    ChargingTariffGroups:      ChargingTariffGroups,
                    ParkingSpaces:             ParkingSpaces,
                    Brands:                    Brands,
                    SigningKeys:               SigningKeys,
                    IdentityKeys:              IdentityKeys,
                    EnergyMeterGroups:         EnergyMeterGroups,
                    EVSETemplates:             EVSETemplates,
                    ChargingStationTemplates:  ChargingStationTemplates,
                    ChargingPoolTemplates:     ChargingPoolTemplates,
                    ChargingTariffTemplates:   ChargingTariffTemplates,
                    EnergyMeterTemplates:      EnergyMeterTemplates,
                    ChargingTariffOffers:      ChargingTariffOffers,
                    DataSource:                DataSource,
                    Created:                   Created,
                    LastChange:                LastChangeDate,
                    CustomData:                CustomData,
                    EVTaler:                   EVTaler,
                    WebPaymentURL:             WebPaymentURL,
                    KeptFrom:                  KeptFrom);

        #endregion


        //ToDo: Technical reachability via: DNS-SRV / DNS-HTTPS Records and/or EV-RoamingNetworks


        // EVRoamingPartners

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new charging station operator (CSO) having the given
        /// charging station operator identification (CSO Id).
        /// </summary>
        /// <param name="Id">The unique identification of the Charging Station Operator.</param>
        /// <param name="RoamingNetwork">The associated roaming network.</param>
        /// <param name="Name">The official (multi-language) name of the EVSE Operator.</param>
        /// <param name="Description">An optional (multi-language) description of the EVSE Operator.</param>
        /// <param name="Logo">An optional logo.</param>
        /// <param name="Address">An optional address of the headquarter.</param>
        /// <param name="GeoLocation">An optional geographical location.</param>
        /// <param name="Telephone">An optional telephone number.</param>
        /// <param name="EMailAddress">An optional e-mail address.</param>
        /// <param name="Homepage">An optional homepage.</param>
        /// <param name="HotlinePhoneNumber">An optional hotline phone number.</param>
        /// <param name="TermsAndConditionsURL">An optional URL of the terms and conditions.</param>
        /// <param name="DataLicenses">Optional data licenses.</param>
        /// <param name="EVTaler">Optionally, its merchant at a GNU Taler merchant backend and the exchanges it accepts.</param>
        /// <param name="WebPaymentURL">An optional URL of its web payment page, not that in the dynamic QR code of a charging station.</param>
        public ChargingStationOperator(ChargingStationOperator_Id                            Id,
                                       //RoamingNetwork                                        RoamingNetwork,
                                       ImmutableI18NString?                                  Name                                   = null,
                                       ImmutableI18NString?                                  Description                            = null,

                                       URL?                                                  Logo                                   = null,
                                       Address?                                              Address                                = null,
                                       GeoCoordinate?                                        GeoLocation                            = null,
                                       PhoneNumber?                                          Telephone                              = null,
                                       EMailAddress?                                         EMailAddress                           = null,
                                       URL?                                                  Homepage                               = null,
                                       PhoneNumber?                                          HotlinePhoneNumber                     = null,
                                       URL?                                                  TermsAndConditionsURL                  = null,
                                       IEnumerable<DataLicense>?                             DataLicenses                           = null,

                                       IEnumerable<ChargingPool>?                            ChargingPools                          = null,
                                       IEnumerable<ChargingTariff>?                          ChargingTariffs                        = null,
                                       IEnumerable<EVSEGroup>?                               EVSEGroups                             = null,
                                       IEnumerable<ChargingStationGroup>?                    ChargingStationGroups                  = null,
                                       IEnumerable<ChargingPoolGroup>?                       ChargingPoolGroups                     = null,
                                       IEnumerable<ChargingTariffGroup>?                     ChargingTariffGroups                   = null,
                                       IEnumerable<ParkingSpace>?                            ParkingSpaces                          = null,
                                       IEnumerable<Brand>?                                   Brands                                 = null,
                                       IEnumerable<EnergyMeterGroup>?                        EnergyMeterGroups                      = null,
                                       IEnumerable<EVSETemplate>?                            EVSETemplates                          = null,
                                       IEnumerable<ChargingStationTemplate>?                 ChargingStationTemplates               = null,
                                       IEnumerable<ChargingPoolTemplate>?                    ChargingPoolTemplates                  = null,
                                       IEnumerable<ChargingTariffTemplate>?                  ChargingTariffTemplates                = null,
                                       IEnumerable<EnergyMeterTemplate>?                     EnergyMeterTemplates                   = null,
                                       IEnumerable<ChargingTariffOffer>?                     ChargingTariffOffers                   = null,

                                       IEnumerable<POIPublicKey>?                            IdentityKeys                           = null,
                                       IEnumerable<POIPublicKey>?                            SigningKeys                            = null,

                                       Timestamped<ChargingStationOperatorAdminStatusType>?  InitialAdminStatus                     = null,
                                       Timestamped<ChargingStationOperatorStatusType>?       InitialStatus                          = null,
                                       UInt16?                                               MaxAdminStatusScheduleSize             = DefaultMaxAdminStatusScheduleSize,
                                       UInt16?                                               MaxStatusScheduleSize                  = DefaultMaxStatusScheduleSize,

                                       String?                                               DataSource                             = null,
                                       DateTimeOffset?                                       Created                                = null,
                                       DateTimeOffset?                                       LastChange                             = null,

                                       CustomDataNew?                                        CustomData                             = null,
                                       UserDefinedDictionary?                                InternalData                           = null,
                                       EVTalerMerchant?                                      EVTaler                                = null,
                                       URL?                                                  WebPaymentURL                          = null)

            : this(true,
                   Id,
                   Name,
                   Description,
                   Logo,
                   Address,
                   GeoLocation,
                   Telephone,
                   EMailAddress,
                   Homepage,
                   HotlinePhoneNumber,
                   TermsAndConditionsURL,
                   DataLicenses,

                   ChargingPools,
                   ChargingTariffs,
                   EVSEGroups,
                   ChargingStationGroups,
                   ChargingPoolGroups,
                   ChargingTariffGroups,
                   ParkingSpaces,
                   Brands,
                   EnergyMeterGroups,
                   EVSETemplates,
                   ChargingStationTemplates,
                   ChargingPoolTemplates,
                   ChargingTariffTemplates,
                   EnergyMeterTemplates,
                   ChargingTariffOffers,

                   IdentityKeys,
                   SigningKeys,

                   InitialAdminStatus,
                   InitialStatus,
                   MaxAdminStatusScheduleSize,
                   MaxStatusScheduleSize,
                   DataSource,
                   Created,
                   LastChange,
                   CustomData,
                   InternalData,
                   EVTaler,
                   WebPaymentURL)

        { }

        /// <summary>
        /// Create a new charging station operator, checking the members of its groups, the groups its charging tariff
        /// offers name and its offers not overlapping only when told so: within a change set they are checked after its
        /// last change (see InvalidGroupOrOffer()), as a charging station moved to another charging pool is no member of
        /// its operator between its removal and its addition.
        /// </summary>
        /// <param name="CheckGroupsAndOffers">Whether to check the members of its groups and its charging tariff offers.</param>
        /// <param name="KeptFrom">Optionally, the earlier version it keeps charging pools of as they are, and their effective members where nothing they are made of changed.</param>
        private ChargingStationOperator(Boolean                                               CheckGroupsAndOffers,
                                        ChargingStationOperator_Id                            Id,
                                        //RoamingNetwork                                        RoamingNetwork,
                                        ImmutableI18NString?                                  Name                                   = null,
                                        ImmutableI18NString?                                  Description                            = null,

                                        URL?                                                  Logo                                   = null,
                                        Address?                                              Address                                = null,
                                        GeoCoordinate?                                        GeoLocation                            = null,
                                        PhoneNumber?                                          Telephone                              = null,
                                        EMailAddress?                                         EMailAddress                           = null,
                                        URL?                                                  Homepage                               = null,
                                        PhoneNumber?                                          HotlinePhoneNumber                     = null,
                                        URL?                                                  TermsAndConditionsURL                  = null,
                                        IEnumerable<DataLicense>?                             DataLicenses                           = null,

                                        IEnumerable<ChargingPool>?                            ChargingPools                          = null,
                                        IEnumerable<ChargingTariff>?                          ChargingTariffs                        = null,
                                        IEnumerable<EVSEGroup>?                               EVSEGroups                             = null,
                                        IEnumerable<ChargingStationGroup>?                    ChargingStationGroups                  = null,
                                        IEnumerable<ChargingPoolGroup>?                       ChargingPoolGroups                     = null,
                                        IEnumerable<ChargingTariffGroup>?                     ChargingTariffGroups                   = null,
                                        IEnumerable<ParkingSpace>?                            ParkingSpaces                          = null,
                                        IEnumerable<Brand>?                                   Brands                                 = null,
                                        IEnumerable<EnergyMeterGroup>?                        EnergyMeterGroups                      = null,
                                        IEnumerable<EVSETemplate>?                            EVSETemplates                          = null,
                                        IEnumerable<ChargingStationTemplate>?                 ChargingStationTemplates               = null,
                                        IEnumerable<ChargingPoolTemplate>?                    ChargingPoolTemplates                  = null,
                                        IEnumerable<ChargingTariffTemplate>?                  ChargingTariffTemplates                = null,
                                        IEnumerable<EnergyMeterTemplate>?                     EnergyMeterTemplates                   = null,
                                        IEnumerable<ChargingTariffOffer>?                     ChargingTariffOffers                   = null,

                                        IEnumerable<POIPublicKey>?                            IdentityKeys                           = null,
                                        IEnumerable<POIPublicKey>?                            SigningKeys                            = null,

                                        Timestamped<ChargingStationOperatorAdminStatusType>?  InitialAdminStatus                     = null,
                                        Timestamped<ChargingStationOperatorStatusType>?       InitialStatus                          = null,
                                        UInt16?                                               MaxAdminStatusScheduleSize             = DefaultMaxAdminStatusScheduleSize,
                                        UInt16?                                               MaxStatusScheduleSize                  = DefaultMaxStatusScheduleSize,

                                        String?                                               DataSource                             = null,
                                        DateTimeOffset?                                       Created                                = null,
                                        DateTimeOffset?                                       LastChange                             = null,

                                        CustomDataNew?                                        CustomData                             = null,
                                        UserDefinedDictionary?                                InternalData                           = null,
                                        EVTalerMerchant?                                      EVTaler                                = null,
                                        URL?                                                  WebPaymentURL                          = null,
                                        ChargingStationOperator?                              KeptFrom                               = null)

            : base(Id,
                   Name ?? I18NString.Create($"Charging Station Operator '{Id}'"),
                   Description,

                   // Since its creation, unless told otherwise.
                   InitialAdminStatus         ?? new Timestamped<ChargingStationOperatorAdminStatusType>(Created ?? Timestamp.Now, ChargingStationOperatorAdminStatusType.Operational),
                   InitialStatus              ?? new Timestamped<ChargingStationOperatorStatusType>     (Created ?? Timestamp.Now, ChargingStationOperatorStatusType.Available),
                   MaxAdminStatusScheduleSize ?? DefaultMaxAdminStatusScheduleSize,
                   MaxStatusScheduleSize      ?? DefaultMaxStatusScheduleSize,

                   DataSource,
                   Created,
                   LastChange,

                   CustomData,
                   InternalData)

        {

            //this.chargingPools = new EntityHashSet<ChargingStationOperator, ChargingPool_Id, ChargingPool>(this);

            this.logo                   = Logo;
            this.address                = Address;
            this.geoLocation            = GeoLocation;
            this.telephone              = Telephone;
            this.eMailAddress           = EMailAddress;
            this.homepage               = Homepage;
            this.hotlinePhoneNumber     = HotlinePhoneNumber;
            this.termsAndConditionsURL  = TermsAndConditionsURL;
            this.WebPaymentURL          = WebPaymentURL;
            this.EVTaler                = EVTaler;

            (this.SigningKeys, this.IdentityKeys) = POIPartyKeys.Check(SigningKeys, IdentityKeys, $"the charging station operator '{Id}'");

            var dataLicenses = (DataLicenses ?? []).ToArray();

            if (dataLicenses.Any(dataLicense => dataLicense is null))
                throw new ArgumentException("Data licenses must not contain null entries!", nameof(DataLicenses));

            if (dataLicenses.Select(dataLicense => dataLicense.Id).Distinct().Count() != dataLicenses.Length)
                throw new ArgumentException("A data license must not be given twice!", nameof(DataLicenses));

            this.immutableDataLicenses  = [.. dataLicenses.Ordered()];

            #region Charging pools, unique by their identifications, as their charging stations and EVSEs

            var chargingPools = (ChargingPools ?? []).ToArray();

            if (chargingPools.Any(chargingPool => chargingPool is null))
                throw new ArgumentException("Charging pools must not contain null entries!", nameof(ChargingPools));

            foreach (var chargingPool in chargingPools)
                if (chargingPool.Id.OperatorId != Id)
                    throw new ArgumentException($"The charging pool '{chargingPool.Id}' does not belong to the operator '{Id}'!", nameof(ChargingPools));

            this.ChargingPools = new (chargingPools, chargingPool => chargingPool.Id, "charging pool", $"the operator '{Id}'");

            // A charging station in two of its charging pools, or an EVSE in two of its charging stations, is refused:
            // proofs, price statements and evidence name them by their identifications alone.
            this.chargingStationIndex  = UniqueIndex(this.ChargingStations, chargingStation => chargingStation.Id, "charging station", Id);
            this.evseIndex             = UniqueIndex(this.EVSEs,            evse            => evse.Id,            "EVSE",             Id);
            this.energyMeterIndex      = UniqueIndex(this.EnergyMeters,     energyMeter     => energyMeter.Id,     "energy meter",     Id);

            #endregion

            #region Charging tariffs, of this operator, and the ones its EVSEs name

            var chargingTariffs = (ChargingTariffs ?? []).ToArray();

            if (chargingTariffs.Any(chargingTariff => chargingTariff is null))
                throw new ArgumentException("Charging tariffs must not contain null entries!", nameof(ChargingTariffs));

            foreach (var chargingTariff in chargingTariffs)
                if (chargingTariff.Id.OperatorId != Id)
                    throw new ArgumentException($"The charging tariff '{chargingTariff.Id}' does not belong to the operator '{Id}'!", nameof(ChargingTariffs));

            this.ChargingTariffs = new (chargingTariffs, chargingTariff => chargingTariff.Id, "charging tariff", $"the operator '{Id}'");

            foreach (var evse in EVSEs)
            {

                foreach (var chargingTariffId in evse.ChargingTariffIds)
                    if (!this.ChargingTariffs.Contains(chargingTariffId))
                        throw new ArgumentException($"The charging tariff '{chargingTariffId}' of the EVSE '{evse.Id}' is unknown at the operator '{Id}'!", nameof(ChargingTariffs));

                foreach (var chargingConnector in evse.ChargingConnectors)
                    foreach (var chargingTariffId in chargingConnector.ChargingTariffIds)
                        if (!this.ChargingTariffs.Contains(chargingTariffId))
                            throw new ArgumentException($"The charging tariff '{chargingTariffId}' of the charging connector '{chargingConnector.Id}' of the EVSE '{evse.Id}' is unknown at the operator '{Id}'!", nameof(ChargingTariffs));

            }

            #endregion

            #region Groups, of this operator (their members: see InvalidGroupOrOffer())

            {

                var evseGroups = (EVSEGroups ?? []).ToArray();

                if (evseGroups.Any(group => group is null))
                    throw new ArgumentException("Groups must not contain null entries!", nameof(EVSEGroups));

                this.EVSEGroups = new (evseGroups, group => group.Id, "EVSE group", $"the operator '{Id}'");

                foreach (var evseGroup in this.EVSEGroups)
                    if (evseGroup.Id.OperatorId != Id)
                        throw new ArgumentException($"The group '{evseGroup.Id}' does not belong to the operator '{Id}'!", nameof(EVSEGroups));

            }

            {

                var chargingStationGroups = (ChargingStationGroups ?? []).ToArray();

                if (chargingStationGroups.Any(group => group is null))
                    throw new ArgumentException("Groups must not contain null entries!", nameof(ChargingStationGroups));

                this.ChargingStationGroups = new (chargingStationGroups, group => group.Id, "charging station group", $"the operator '{Id}'");

                foreach (var chargingStationGroup in this.ChargingStationGroups)
                    if (chargingStationGroup.Id.OperatorId != Id)
                        throw new ArgumentException($"The group '{chargingStationGroup.Id}' does not belong to the operator '{Id}'!", nameof(ChargingStationGroups));

            }

            {

                var chargingPoolGroups = (ChargingPoolGroups ?? []).ToArray();

                if (chargingPoolGroups.Any(group => group is null))
                    throw new ArgumentException("Groups must not contain null entries!", nameof(ChargingPoolGroups));

                this.ChargingPoolGroups = new (chargingPoolGroups, group => group.Id, "charging pool group", $"the operator '{Id}'");

                foreach (var chargingPoolGroup in this.ChargingPoolGroups)
                    if (chargingPoolGroup.Id.OperatorId != Id)
                        throw new ArgumentException($"The group '{chargingPoolGroup.Id}' does not belong to the operator '{Id}'!", nameof(ChargingPoolGroups));

            }

            {

                var chargingTariffGroups = (ChargingTariffGroups ?? []).ToArray();

                if (chargingTariffGroups.Any(group => group is null))
                    throw new ArgumentException("Groups must not contain null entries!", nameof(ChargingTariffGroups));

                this.ChargingTariffGroups = new (chargingTariffGroups, group => group.Id, "charging tariff group", $"the operator '{Id}'");

                foreach (var chargingTariffGroup in this.ChargingTariffGroups)
                    if (chargingTariffGroup.Id.OperatorId != Id)
                        throw new ArgumentException($"The group '{chargingTariffGroup.Id}' does not belong to the operator '{Id}'!", nameof(ChargingTariffGroups));

            }

            {

                var energyMeterGroups = (EnergyMeterGroups ?? []).ToArray();

                if (energyMeterGroups.Any(group => group is null))
                    throw new ArgumentException("Groups must not contain null entries!", nameof(EnergyMeterGroups));

                this.EnergyMeterGroups = new (energyMeterGroups, group => group.Id, "energy meter group", $"the operator '{Id}'");

            }

            {

                var parkingSpaces = (ParkingSpaces ?? []).ToArray();

                if (parkingSpaces.Any(parkingSpace => parkingSpace is null))
                    throw new ArgumentException("Parking spaces must not contain null entries!", nameof(ParkingSpaces));

                this.ParkingSpaces = new (parkingSpaces, parkingSpace => parkingSpace.Id, "parking space", $"the operator '{Id}'");

                // Garages, sensors and products are those of parking operators.
                foreach (var parkingSpace in this.ParkingSpaces)
                    if (parkingSpace.ParkingGarageId.HasValue || parkingSpace.ParkingSensorIds.Length > 0 || parkingSpace.ParkingProductIds.Length > 0)
                        throw new ArgumentException($"The parking space '{parkingSpace.Id}' of the operator '{Id}' can be in no parking garage, and have no parking sensors or parking products: only those of a parking operator can!", nameof(ParkingSpaces));

            }

            this.Brands = new (Brands, brand => brand.Id, "brand", $"the operator '{Id}'");

            #endregion

            #region Templates, of this operator, and those its members name

            this.EVSETemplates             = new (EVSETemplates,            template => template.Id, "EVSE template",             $"the operator '{Id}'");
            this.ChargingStationTemplates  = new (ChargingStationTemplates, template => template.Id, "charging station template", $"the operator '{Id}'");
            this.ChargingPoolTemplates     = new (ChargingPoolTemplates,    template => template.Id, "charging pool template",    $"the operator '{Id}'");
            this.ChargingTariffTemplates   = new (ChargingTariffTemplates,  template => template.Id, "charging tariff template",  $"the operator '{Id}'");
            this.EnergyMeterTemplates      = new (EnergyMeterTemplates,     template => template.Id, "energy meter template",     $"the operator '{Id}'");

            foreach (var template in this.EVSETemplates)
            {

                if (template.Id.OperatorId != Id)
                    throw new ArgumentException($"The template '{template.Id}' does not belong to the operator '{Id}'!", nameof(EVSETemplates));

                if (template.ChargingTariffId.HasValue && !this.ChargingTariffs.Contains(template.ChargingTariffId.Value))
                    throw new ArgumentException($"The charging tariff '{template.ChargingTariffId}' of the template '{template.Id}' is unknown at the operator '{Id}'!", nameof(EVSETemplates));

            }

            foreach (var template in this.ChargingStationTemplates)
            {

                if (template.Id.OperatorId != Id)
                    throw new ArgumentException($"The template '{template.Id}' does not belong to the operator '{Id}'!", nameof(ChargingStationTemplates));

                if (template.ChargingTariffId.HasValue && !this.ChargingTariffs.Contains(template.ChargingTariffId.Value))
                    throw new ArgumentException($"The charging tariff '{template.ChargingTariffId}' of the template '{template.Id}' is unknown at the operator '{Id}'!", nameof(ChargingStationTemplates));

            }

            foreach (var template in this.ChargingPoolTemplates)
            {

                if (template.Id.OperatorId != Id)
                    throw new ArgumentException($"The template '{template.Id}' does not belong to the operator '{Id}'!", nameof(ChargingPoolTemplates));

                if (template.ChargingTariffId.HasValue && !this.ChargingTariffs.Contains(template.ChargingTariffId.Value))
                    throw new ArgumentException($"The charging tariff '{template.ChargingTariffId}' of the template '{template.Id}' is unknown at the operator '{Id}'!", nameof(ChargingPoolTemplates));

            }

            foreach (var template in this.ChargingTariffTemplates)
                if (template.Id.OperatorId != Id)
                    throw new ArgumentException($"The template '{template.Id}' does not belong to the operator '{Id}'!", nameof(ChargingTariffTemplates));

            // The templates its members name, of this operator.
            foreach (var evse in EVSEs)
                foreach (var templateId in evse.TemplateIds)
                    if (!this.EVSETemplates.Contains(templateId))
                        throw new ArgumentException($"The template '{templateId}' of the EVSE '{evse.Id}' is unknown at the operator '{Id}'!", nameof(EVSETemplates));

            foreach (var chargingStation in ChargingStations)
                foreach (var templateId in chargingStation.TemplateIds)
                    if (!this.ChargingStationTemplates.Contains(templateId))
                        throw new ArgumentException($"The template '{templateId}' of the charging station '{chargingStation.Id}' is unknown at the operator '{Id}'!", nameof(ChargingStationTemplates));

            foreach (var chargingPool in this.ChargingPools)
                foreach (var templateId in chargingPool.TemplateIds)
                    if (!this.ChargingPoolTemplates.Contains(templateId))
                        throw new ArgumentException($"The template '{templateId}' of the charging pool '{chargingPool.Id}' is unknown at the operator '{Id}'!", nameof(ChargingPoolTemplates));

            foreach (var chargingTariff in this.ChargingTariffs)
                foreach (var templateId in chargingTariff.TemplateIds)
                    if (!this.ChargingTariffTemplates.Contains(templateId))
                        throw new ArgumentException($"The template '{templateId}' of the charging tariff '{chargingTariff.Id}' is unknown at the operator '{Id}'!", nameof(ChargingTariffTemplates));

            foreach (var energyMeter in EnergyMeters)
                foreach (var templateId in energyMeter.TemplateIds)
                    if (!this.EnergyMeterTemplates.Contains(templateId))
                        throw new ArgumentException($"The template '{templateId}' of the energy meter '{energyMeter.Id}' is unknown at the operator '{Id}'!", nameof(EnergyMeterTemplates));

            #endregion

            #region Charging tariff offers: naming no operator but itself (their groups: see InvalidGroupOrOffer())

            this.ChargingTariffOffers = new (ChargingTariffOffers, offer => offer.Id, "charging tariff offer", $"the operator '{Id}'");

            foreach (var offer in this.ChargingTariffOffers)
                foreach (var operatorId in offer.ChargingStationOperatorIds)
                    if (operatorId != Id)
                        throw new ArgumentException($"The charging tariff offer '{offer.Id}' of the operator '{Id}' must not name the operator '{operatorId}'!", nameof(ChargingTariffOffers));

            #endregion

            #region Effective charging tariffs, charging pools, charging stations and EVSEs, with the properties their templates give them

            this.effectiveChargingTariffs = CalculateEffectiveChargingTariffs();
            if (KeptFrom is not null)
                this.keptChargingPools = new (this.ChargingPools.Where(chargingPool => KeptFrom.TryGetChargingPool(chargingPool.Id, out var keptChargingPool) &&
                                                                                         ReferenceEquals(keptChargingPool, chargingPool)),
                                              ReferenceEqualityComparer.Instance);

            (this.effectiveEVSEs, this.effectiveChargingStations, this.effectiveChargingPoolIndex) = CalculateEffective(Previous: KeptFrom);
            this.effectiveChargingPools = new (CalculateEffectiveChargingPools);
            this.evseTimeZones          = new (CalculateEVSETimeZones);

            #endregion

            #region The members of its groups, the groups of its offers, and its offers not overlapping in the time zones of its EVSEs

            if (CheckGroupsAndOffers && InvalidGroupOrOffer() is String groupOrOfferError)
                throw new ArgumentException(groupOrOfferError, nameof(ChargingTariffOffers));

            #endregion

            #region The payment option EVTaler only with an EV Taler merchant and a secure dynamic QR code

            if (CheckGroupsAndOffers && InvalidPaymentOption() is String paymentOptionError)
                throw new ArgumentException(paymentOptionError, nameof(EVTaler));

            #endregion

        }

        #endregion

        #region (internal) InvalidGroupOrOffer()

        /// <summary>
        /// The error, when a group of this operator names a member it does not have, a charging tariff offer of it names a
        /// group it does not have, or two of its offers overlap; null when there is none. A change set checks it after its
        /// last change, not after every change: a charging station moved to another charging pool is removed and added
        /// again, and is no member of this operator in between, though its groups still name it and its EVSEs.
        /// </summary>
        internal String? InvalidGroupOrOffer()
        {

            foreach (var evseGroup in EVSEGroups)
                foreach (var memberId in evseGroup.EVSEIds)
                    if (!evseIndex.ContainsKey(memberId))
                        return $"The member '{memberId}' of the group '{evseGroup.Id}' is unknown at the operator '{Id}'!";

            foreach (var chargingStationGroup in ChargingStationGroups)
                foreach (var memberId in chargingStationGroup.ChargingStationIds)
                    if (!chargingStationIndex.ContainsKey(memberId))
                        return $"The member '{memberId}' of the group '{chargingStationGroup.Id}' is unknown at the operator '{Id}'!";

            foreach (var chargingPoolGroup in ChargingPoolGroups)
                foreach (var memberId in chargingPoolGroup.ChargingPoolIds)
                    if (!ChargingPools.Contains(memberId))
                        return $"The member '{memberId}' of the group '{chargingPoolGroup.Id}' is unknown at the operator '{Id}'!";

            foreach (var chargingTariffGroup in ChargingTariffGroups)
                foreach (var memberId in chargingTariffGroup.ChargingTariffIds)
                    if (!ChargingTariffs.Contains(memberId))
                        return $"The member '{memberId}' of the group '{chargingTariffGroup.Id}' is unknown at the operator '{Id}'!";

            // The energy meters of its own charging pools, charging stations and EVSEs.
            foreach (var energyMeterGroup in EnergyMeterGroups)
                foreach (var memberId in energyMeterGroup.EnergyMeterIds)
                    if (!energyMeterIndex.ContainsKey(memberId))
                        return $"The member '{memberId}' of the group '{energyMeterGroup.Id}' is unknown at the operator '{Id}'!";

            foreach (var offer in ChargingTariffOffers)
            {

                foreach (var groupId in offer.EVSEGroupIds)
                    if (!EVSEGroups.Contains(groupId))
                        return $"The EVSE group '{groupId}' of the charging tariff offer '{offer.Id}' is unknown at the operator '{Id}'!";

                foreach (var groupId in offer.ChargingStationGroupIds)
                    if (!ChargingStationGroups.Contains(groupId))
                        return $"The charging station group '{groupId}' of the charging tariff offer '{offer.Id}' is unknown at the operator '{Id}'!";

                foreach (var groupId in offer.ChargingPoolGroupIds)
                    if (!ChargingPoolGroups.Contains(groupId))
                        return $"The charging pool group '{groupId}' of the charging tariff offer '{offer.Id}' is unknown at the operator '{Id}'!";

            }

            return OverlappingOffers();

        }

        #endregion

        #region (internal) InvalidPaymentOption()

        /// <summary>
        /// The error, when a charging pool or charging pool template of this operator names the payment option EVTaler
        /// while the operator has no EV Taler merchant (concepts/EVTaler.md, section 4.1), or a charging pool as it is at
        /// runtime, with what its templates give it, names it without the authentication mode SecureDynamicQRCode: every
        /// EV Taler session names the one-time password its EVSE gives right then (decision D8); null when there is none.
        /// A change set checks it after its last change, as InvalidGroupOrOffer(), so that it may add the merchant, the
        /// payment option and the authentication mode in any order. Checking the templates as well covers every effective
        /// charging pool, as it takes their payment options.
        /// </summary>
        internal String? InvalidPaymentOption()
        {

            if (EVTaler is null)
            {

                foreach (var chargingPool in ChargingPools)
                    if (chargingPool.PaymentOptions.Contains(PaymentOptions.EVTaler))
                        return $"The charging pool '{chargingPool.Id}' names the payment option '{PaymentOptions.EVTaler}', but its operator '{Id}' has no EV Taler merchant!";

                foreach (var chargingPoolTemplate in ChargingPoolTemplates)
                    if (chargingPoolTemplate.PaymentOptions.Contains(PaymentOptions.EVTaler))
                        return $"The charging pool template '{chargingPoolTemplate.Id}' names the payment option '{PaymentOptions.EVTaler}', but its operator '{Id}' has no EV Taler merchant!";

                return null;

            }

            foreach (var chargingPool in ChargingPools)
            {

                var effectiveChargingPool = EffectiveChargingPool(chargingPool);

                if (effectiveChargingPool.PaymentOptions.Contains(PaymentOptions.EVTaler) &&
                    !effectiveChargingPool.AuthenticationModes.Any(authenticationMode => authenticationMode.Type == AuthenticationMode.SecureDynamicQRCodeType))
                    return $"The charging pool '{chargingPool.Id}' names the payment option '{PaymentOptions.EVTaler}' without the authentication mode '{AuthenticationMode.SecureDynamicQRCodeType}': an EV Taler session names the one-time password its EVSE gives right then!";

            }

            return null;

        }

        #endregion


        #region  Data/(Admin-)Status management

        #region OnData/(Admin)StatusChanged

        private readonly Lock                                                statusEventsLock  = new ();
        private          OnChargingStationOperatorAdminStatusChangedDelegate?  onAdminStatusChanged;
        private          OnChargingStationOperatorStatusChangedDelegate?       onStatusChanged;

        /// <summary>
        /// An event fired whenever the admin status changed.
        /// </summary>
        public event OnChargingStationOperatorAdminStatusChangedDelegate?  OnAdminStatusChanged
        {

            add
            {
                lock (statusEventsLock)
                {
                    onAdminStatusChanged += value;
                    ListenToAdminStatus(onAdminStatusChanged is not null);
                }
            }

            remove
            {
                lock (statusEventsLock)
                {
                    onAdminStatusChanged -= value;
                    ListenToAdminStatus(onAdminStatusChanged is not null);
                }
            }

        }

        /// <summary>
        /// An event fired whenever the dynamic status changed.
        /// </summary>
        public event OnChargingStationOperatorStatusChangedDelegate?       OnStatusChanged
        {

            add
            {
                lock (statusEventsLock)
                {
                    onStatusChanged += value;
                    ListenToStatus(onStatusChanged is not null);
                }
            }

            remove
            {
                lock (statusEventsLock)
                {
                    onStatusChanged -= value;
                    ListenToStatus(onStatusChanged is not null);
                }
            }

        }

        /// <inheritdoc/>
        protected override Task OnAdminStatusScheduleChanged(DateTimeOffset                                       Timestamp,
                                                             EventTracking_Id                                     EventTrackingId,
                                                             Timestamped<ChargingStationOperatorAdminStatusType>  NewStatus,
                                                             Timestamped<ChargingStationOperatorAdminStatusType>  OldStatus,
                                                             Context?                                             DataSource)

            => UpdateAdminStatus(Timestamp, EventTrackingId, OldStatus, NewStatus, DataSource);

        /// <inheritdoc/>
        protected override Task OnStatusScheduleChanged(DateTimeOffset                                  Timestamp,
                                                        EventTracking_Id                                EventTrackingId,
                                                        Timestamped<ChargingStationOperatorStatusType>  NewStatus,
                                                        Timestamped<ChargingStationOperatorStatusType>  OldStatus,
                                                        Context?                                        DataSource)

            => UpdateStatus(Timestamp, EventTrackingId, OldStatus, NewStatus, DataSource);

        #endregion


        #region (internal) UpdateAdminStatus(Timestamp, EventTrackingId, NewStatus, OldStatus, DataSource)

        /// <summary>
        /// Update the current admin status.
        /// </summary>
        /// <param name="Timestamp">The timestamp when this change was detected.</param>
        /// <param name="EventTrackingId">An optional event tracking identification for correlating this request with other events.</param>
        /// <param name="OldStatus">The old charging station admin status.</param>
        /// <param name="NewStatus">The new charging station admin status.</param>
        /// <param name="DataSource">The optional source of the status.</param>
        internal async Task UpdateAdminStatus(DateTimeOffset                                        Timestamp,
                                              EventTracking_Id                                      EventTrackingId,
                                              Timestamped<ChargingStationOperatorAdminStatusType>  OldStatus,
                                              Timestamped<ChargingStationOperatorAdminStatusType>  NewStatus,
                                              Context?                                              DataSource   = null)
        {

            var onAdminStatusChanged = this.onAdminStatusChanged;
            if (onAdminStatusChanged is not null)
                await onAdminStatusChanged(Timestamp,
                                           EventTrackingId,
                                           this,
                                           OldStatus,
                                           NewStatus,
                                           DataSource);

        }

        #endregion

        #region (internal) UpdateStatus     (Timestamp, EventTrackingId, NewStatus, OldStatus, DataSource)

        /// <summary>
        /// Update the current status.
        /// </summary>
        /// <param name="Timestamp">The timestamp when this change was detected.</param>
        /// <param name="EventTrackingId">An optional event tracking identification for correlating this request with other events.</param>
        /// <param name="OldStatus">The old EVSE status.</param>
        /// <param name="NewStatus">The new EVSE status.</param>
        /// <param name="DataSource">The optional source of the status.</param>
        internal async Task UpdateStatus(DateTimeOffset                                   Timestamp,
                                         EventTracking_Id                                 EventTrackingId,
                                         Timestamped<ChargingStationOperatorStatusType>  OldStatus,
                                         Timestamped<ChargingStationOperatorStatusType>  NewStatus,
                                         Context?                                         DataSource   = null)
        {

            var onStatusChanged = this.onStatusChanged;
            if (onStatusChanged is not null)
                await onStatusChanged(Timestamp,
                                      EventTrackingId,
                                      this,
                                      OldStatus,
                                      NewStatus,
                                      DataSource);

        }

        #endregion

        #endregion


        #region (private) LogEvent(Logger, LogHandler, ...)

        private Task LogEvent<TDelegate>(TDelegate?                                         Logger,
                                         Func<TDelegate, Task>                              LogHandler,
                                         [CallerArgumentExpression(nameof(Logger))] String  EventName   = "",
                                         [CallerMemberName()]                       String  Command     = "")

            where TDelegate : Delegate

                => LogEvent(
                       nameof(ChargingStationOperator),
                       Logger,
                       LogHandler,
                       EventName,
                       Command
                   );

        #endregion


        #region Operator overloading

        #region Operator == (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator == (ChargingStationOperator ChargingStationOperator1,
                                           ChargingStationOperator ChargingStationOperator2)
        {

            if (Object.ReferenceEquals(ChargingStationOperator1, ChargingStationOperator2))
                return true;

            if (ChargingStationOperator1 is null || ChargingStationOperator2 is null)
                return false;

            return ChargingStationOperator1.Equals(ChargingStationOperator2);

        }

        #endregion

        #region Operator != (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>False if both match; True otherwise.</returns>
        public static Boolean operator != (ChargingStationOperator ChargingStationOperator1,
                                           ChargingStationOperator ChargingStationOperator2)

            => !(ChargingStationOperator1 == ChargingStationOperator2);

        #endregion

        #region Operator <  (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator < (ChargingStationOperator ChargingStationOperator1,
                                          ChargingStationOperator ChargingStationOperator2)

            => ChargingStationOperator1 is null
                   ? throw new ArgumentNullException(nameof(ChargingStationOperator1), "The given charging station operator must not be null!")
                   : ChargingStationOperator1.CompareTo(ChargingStationOperator2) < 0;

        #endregion

        #region Operator <= (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator <= (ChargingStationOperator ChargingStationOperator1,
                                           ChargingStationOperator ChargingStationOperator2)

            => !(ChargingStationOperator1 > ChargingStationOperator2);

        #endregion

        #region Operator >  (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator > (ChargingStationOperator ChargingStationOperator1,
                                          ChargingStationOperator ChargingStationOperator2)

            => ChargingStationOperator1 is null
                   ? throw new ArgumentNullException(nameof(ChargingStationOperator1), "The given charging station operator must not be null!")
                   : ChargingStationOperator1.CompareTo(ChargingStationOperator2) > 0;

        #endregion

        #region Operator >= (ChargingStationOperator1, ChargingStationOperator2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator1">A charging station operator.</param>
        /// <param name="ChargingStationOperator2">Another charging station operator.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator >= (ChargingStationOperator ChargingStationOperator1,
                                           ChargingStationOperator ChargingStationOperator2)

            => !(ChargingStationOperator1 < ChargingStationOperator2);

        #endregion

        #endregion

        #region IComparable<ChargingStationOperator> Members

        #region CompareTo(Object)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="Object">An object to compare with.</param>
        public override Int32 CompareTo(Object? Object)

            => Object is ChargingStationOperator chargingStationOperator
                   ? CompareTo(chargingStationOperator)
                   : throw new ArgumentException("The given object is not a charging station operator!",
                                                 nameof(Object));

        #endregion

        #region CompareTo(ChargingStationOperator)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="ChargingStationOperator">A charging station operator object to compare with.</param>
        public Int32 CompareTo(ChargingStationOperator? ChargingStationOperator)
        {

            if (ChargingStationOperator is null)
                throw new ArgumentNullException(nameof(ChargingStationOperator), "The given charging station operator must not be null!");

            return Id.CompareTo(ChargingStationOperator.Id);

        }

        #endregion

        #endregion

        #region IEquatable<ChargingStationOperator> Members

        #region Equals(Object)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="Object">An object to compare with.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public override Boolean Equals(Object? Object)

            => Object is ChargingStationOperator chargingStationOperator &&
                   Equals(chargingStationOperator);

        #endregion

        #region Equals(Operator)

        /// <summary>
        /// Compares two Charging Station Operators for equality.
        /// </summary>
        /// <param name="Operator">An Charging Station Operator to compare with.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public Boolean Equals(ChargingStationOperator? ChargingStationOperator)

            => ChargingStationOperator is not null &&

               Id.Equals(ChargingStationOperator.Id);

        #endregion

        #endregion

        #region (override) GetHashCode()

        /// <summary>
        /// Get the hash code of this object.
        /// </summary>
        public override Int32 GetHashCode()

            => Id.GetHashCode();

        #endregion

        #region (override) ToString()

        /// <summary>
        /// Return a text representation of this object.
        /// </summary>
        public override String ToString()

            => String.Concat(
                   "'",
                   Name.FirstText(),
                   "' (",
                   Id.ToString(),
                   ")"
               );

        #endregion


    }

}

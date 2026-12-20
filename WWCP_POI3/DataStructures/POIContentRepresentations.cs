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

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The canonical JSON and the deterministic CBOR content of the entities having child arrays, kept with the entities:
    /// they are immutable and shared by the versions that did not change them, so the JSON and CBOR ETags of a version
    /// write what it changed and the paths to the root, and hash the rest as it is kept (SPECIFICATION.md, section 8.7).
    /// </summary>
    /// <remarks>
    /// Canonical JSON and deterministic CBOR are made of the representations of the children: an entity with child arrays
    /// writes its JSON without them, a marker in the place of each child array having children, and its content is the
    /// pieces between the markers and, in their places, the arrays of the contents of its children, each as its parent
    /// embeds it (ToJSON(Embedded: true)). The CBOR content is the keys and values of the JSON content (CBORJSON).
    /// A child without child arrays, e.g. an EVSE, writes its JSON once for both: the JSON and the CBOR ETags of a
    /// version are calculated together (ETag.cs), and the effective tree takes its canonical JSON as well (LeafJSON).
    /// </remarks>
    internal static class POIContentRepresentations
    {

        #region Data

        /// <summary>
        /// The content of an entity in one format: its own bytes, and the contents of its children in their places.
        /// </summary>
        private sealed class Representation(Object[] Pieces)
        {
            /// <summary>
            /// Byte arrays and representations of children, in their order.
            /// </summary>
            public readonly Object[] Pieces = Pieces;
        }

        /// <summary>
        /// What is kept with an entity: its JSON and its CBOR content.
        /// </summary>
        private sealed class Entry
        {
            public Representation? JSON;
            public Representation? CBOR;
        }

        /// <summary>
        /// A child array of an entity: its name and the contents of its children.
        /// </summary>
        private readonly record struct ChildArray(String                 Name,
                                                  Func<Representation>[]  Children);

        private static readonly ConditionalWeakTable<Object, Entry> entries = new ();

        /// <summary>
        /// A random number of this process, in the markers of the child arrays.
        /// </summary>
        private static readonly String markerNonce     = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        private static readonly Byte[] jsonArrayStart  = "["u8.ToArray();
        private static readonly Byte[] jsonArrayEnd    = "]"u8.ToArray();
        private static readonly Byte[] jsonComma       = ","u8.ToArray();

        #endregion


        #region TryDigest(Entity, Format, HashAlgorithm, out Digest)

        /// <summary>
        /// The digest of the canonical JSON or the deterministic CBOR content of the given entity, if it is one having child
        /// arrays: of a roaming network, its parties, charging pools and charging stations.
        /// </summary>
        /// <param name="Entity">An entity.</param>
        /// <param name="Format">The format, JSON or CBOR.</param>
        /// <param name="HashAlgorithm">The hash algorithm.</param>
        /// <param name="Digest">The digest of its content.</param>
        public static Boolean TryDigest(Object                           Entity,
                                        ETagFormat                       Format,
                                        ETagHashAlgorithm                HashAlgorithm,
                                        [NotNullWhen(true)] out Byte[]?  Digest)
        {

            if (Format is not (ETagFormat.JSON or ETagFormat.CBOR) ||
                RepresentationOf(Entity, Format) is not Representation representation)
            {
                Digest = null;
                return false;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithm switch {
                                                            ETagHashAlgorithm.SHA256  => HashAlgorithmName.SHA256,
                                                            ETagHashAlgorithm.SHA384  => HashAlgorithmName.SHA384,
                                                            ETagHashAlgorithm.SHA512  => HashAlgorithmName.SHA512,
                                                            _                         => throw new ArgumentOutOfRangeException(nameof(HashAlgorithm), "Unsupported ETag hash algorithm!")
                                                        });

            Append(hash, representation);

            Digest = hash.GetHashAndReset();
            return true;

        }

        #endregion

        #region ToBytes(Entity, Format)

        /// <summary>
        /// The canonical JSON or the deterministic CBOR content of the given entity as one byte array, if it is one having
        /// child arrays.
        /// </summary>
        /// <param name="Entity">An entity.</param>
        /// <param name="Format">The format, JSON or CBOR.</param>
        public static Byte[]? ToBytes(Object      Entity,
                                      ETagFormat  Format)
        {

            if (RepresentationOf(Entity, Format) is not Representation representation)
                return null;

            var bytes = new MemoryStream();
            Write(bytes, representation);
            return bytes.ToArray();

        }

        #endregion


        #region (private) RepresentationOf(Entity, Format)

        private static Representation? RepresentationOf(Object      Entity,
                                                        ETagFormat  Format)

            => Entity switch {
                   RoamingNetwork           roamingNetwork           => Of(roamingNetwork,           Format),
                   ChargingStationOperator  chargingStationOperator  => Of(chargingStationOperator,  Format),
                   EMobilityProvider        eMobilityProvider        => Of(eMobilityProvider,        Format),
                   GridOperator             gridOperator             => Of(gridOperator,             Format),
                   ParkingOperator          parkingOperator          => Of(parkingOperator,          Format),
                   ChargingStationManufacturer       chargingStationManufacturer       => Of(chargingStationManufacturer,      Format),
                   EnergyMeterManufacturer           energyMeterManufacturer           => Of(energyMeterManufacturer,          Format),
                   TransparencySoftwareManufacturer  transparencySoftwareManufacturer  => Of(transparencySoftwareManufacturer, Format),
                   ConformityAssessmentBody          conformityAssessmentBody          => Of(conformityAssessmentBody,         Format),
                   ChargingPool             chargingPool             => Of(chargingPool,             Format),
                   ChargingStation          chargingStation          => Of(chargingStation,          Format),
                   _                                                 => null
               };

        #endregion

        #region (private) Of(RoamingNetwork,          Format)

        private static Representation Of(RoamingNetwork  RoamingNetwork,
                                         ETagFormat      Format)

            => Kept(RoamingNetwork, Format, () => Compose(

                   // As its content has it: ToJSON(IncludeETags: false), without its child arrays.
                   RoamingNetwork.ToJSON(Embedded:                                 false,
                                         ExpandRoamingNetworkIds:                  InfoStatus.ShowIdOnly,
                                         ExpandChargingStationOperatorIds:         InfoStatus.Expanded,
                                         ExpandChargingPoolIds:                    InfoStatus.ShowIdOnly,
                                         ExpandChargingStationIds:                 InfoStatus.ShowIdOnly,
                                         ExpandEVSEIds:                            InfoStatus.ShowIdOnly,
                                         ExpandBrandIds:                           InfoStatus.ShowIdOnly,
                                         ExpandDataLicenses:                       InfoStatus.Expanded,
                                         ExpandEMobilityProviderId:                InfoStatus.ShowIdOnly,
                                         CustomRoamingNetworkSerializer:           null,
                                         CustomChargingStationOperatorSerializer:  null,
                                         IncludeETags:                             false,
                                         ETagDigestEncoding:                       null,
                                         IncludeChildArrays:                       false),

                   [ Array(RoamingNetwork.PropertyKeys.ChargingStationOperators,          RoamingNetwork.ChargingStationOperators,         party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.ChargingStationManufacturers,      RoamingNetwork.ChargingStationManufacturers,     party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.EMobilityProviders,                RoamingNetwork.EMobilityProviders,               party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.GridOperators,                     RoamingNetwork.GridOperators,                    party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.ParkingOperators,                  RoamingNetwork.ParkingOperators,                 party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.EnergyMeterManufacturers,          RoamingNetwork.EnergyMeterManufacturers,         party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.TransparencySoftwareManufacturers, RoamingNetwork.TransparencySoftwareManufacturers, party => () => Of(party, Format)),
                     Array(RoamingNetwork.PropertyKeys.ConformityAssessmentBodies,        RoamingNetwork.ConformityAssessmentBodies,       party => () => Of(party, Format)),
                     // Without child arrays: each its JSON as the network embeds it.
                     Array(RoamingNetwork.PropertyKeys.CalibrationLaboratories,           RoamingNetwork.CalibrationLaboratories,          party => () => Leaf(party, () => party.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(ChargingStationOperator, Format)

        private static Representation Of(ChargingStationOperator  ChargingStationOperator,
                                         ETagFormat               Format)

            => Kept(ChargingStationOperator, Format, () => Compose(

                   // As its roaming network embeds it, without its child arrays.
                   ChargingStationOperator.ToJSON(Embedded:                                 true,
                                                  ExpandChargingPoolIds:                    InfoStatus.ShowIdOnly,
                                                  ExpandChargingStationIds:                 InfoStatus.ShowIdOnly,
                                                  ExpandEVSEIds:                            InfoStatus.ShowIdOnly,
                                                  ExpandBrandIds:                           InfoStatus.ShowIdOnly,
                                                  ExpandDataLicenses:                       InfoStatus.Expanded,
                                                  CustomChargingStationOperatorSerializer:  null,
                                                  IncludeChildArrays:                       false),

                   [ Array(ChargingStationOperator.PropertyKeys.ChargingTariffs,           ChargingStationOperator.ChargingTariffs,           value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingPools,             ChargingStationOperator.ChargingPools,             value => () => Of(value, Format)),
                     Array(ChargingStationOperator.PropertyKeys.EVSETemplates,             ChargingStationOperator.EVSETemplates,             value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingStationTemplates,  ChargingStationOperator.ChargingStationTemplates,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingPoolTemplates,     ChargingStationOperator.ChargingPoolTemplates,     value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingTariffTemplates,   ChargingStationOperator.ChargingTariffTemplates,   value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.EnergyMeterTemplates,      ChargingStationOperator.EnergyMeterTemplates,      value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.EVSEGroups,                ChargingStationOperator.EVSEGroups,                value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingStationGroups,     ChargingStationOperator.ChargingStationGroups,     value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingPoolGroups,        ChargingStationOperator.ChargingPoolGroups,        value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingTariffGroups,      ChargingStationOperator.ChargingTariffGroups,      value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.EnergyMeterGroups,         ChargingStationOperator.EnergyMeterGroups,         value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ChargingTariffOffers,      ChargingStationOperator.ChargingTariffOffers,      value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ChargingStationOperator.PropertyKeys.ParkingSpaces,             ChargingStationOperator.ParkingSpaces,             value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(EMobilityProvider,       Format)

        private static Representation Of(EMobilityProvider  EMobilityProvider,
                                         ETagFormat         Format)

            => Kept(EMobilityProvider, Format, () => Compose(

                   EMobilityProvider.ToJSON(Embedded: true, IncludeETags: false, ETagDigestEncoding: null, CustomEMobilityProviderSerializer: null, IncludeChildArrays: false),

                   [ Array(EMobilityProvider.PropertyKeys.EVSEGroups,             EMobilityProvider.EVSEGroups,             value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(EMobilityProvider.PropertyKeys.ChargingStationGroups,  EMobilityProvider.ChargingStationGroups,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(EMobilityProvider.PropertyKeys.ChargingPoolGroups,     EMobilityProvider.ChargingPoolGroups,     value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(EMobilityProvider.PropertyKeys.ChargingTariffOffers,   EMobilityProvider.ChargingTariffOffers,   value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(GridOperator,            Format)

        private static Representation Of(GridOperator  GridOperator,
                                         ETagFormat    Format)

            => Kept(GridOperator, Format, () => Compose(

                   GridOperator.ToJSON(IncludeChildArrays: false),

                   [ Array(GridOperator.PropertyKeys.GridConnectionPoints,  GridOperator.GridConnectionPoints,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(GridOperator.PropertyKeys.EnergyMeterTemplates,  GridOperator.EnergyMeterTemplates,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(GridOperator.PropertyKeys.EnergyMeterGroups,     GridOperator.EnergyMeterGroups,     value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(ChargingStationManufacturer, Format)

        private static Representation Of(ChargingStationManufacturer       ChargingStationManufacturer,
                                         ETagFormat                        Format)

            => Kept(ChargingStationManufacturer, Format, () => Compose(

                   ChargingStationManufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),

                   [ Array(ChargingStationManufacturer.PropertyKeys.Models,  ChargingStationManufacturer.Models,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(EnergyMeterManufacturer, Format)

        private static Representation Of(EnergyMeterManufacturer           EnergyMeterManufacturer,
                                         ETagFormat                        Format)

            => Kept(EnergyMeterManufacturer, Format, () => Compose(

                   EnergyMeterManufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),

                   [ Array(EnergyMeterManufacturer.PropertyKeys.Models,  EnergyMeterManufacturer.Models,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(TransparencySoftwareManufacturer, Format)

        private static Representation Of(TransparencySoftwareManufacturer  TransparencySoftwareManufacturer,
                                         ETagFormat                        Format)

            => Kept(TransparencySoftwareManufacturer, Format, () => Compose(

                   TransparencySoftwareManufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),

                   [ Array(TransparencySoftwareManufacturer.PropertyKeys.TransparencySoftware,  TransparencySoftwareManufacturer.TransparencySoftware,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(ConformityAssessmentBody, Format)

        private static Representation Of(ConformityAssessmentBody  ConformityAssessmentBody,
                                         ETagFormat                Format)

            => Kept(ConformityAssessmentBody, Format, () => Compose(

                   ConformityAssessmentBody.ToJSON(Embedded: true, IncludeChildArrays: false),

                   [ Array(ConformityAssessmentBody.PropertyKeys.Certificates,  ConformityAssessmentBody.Certificates,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(ParkingOperator,         Format)

        private static Representation Of(ParkingOperator  ParkingOperator,
                                         ETagFormat       Format)

            => Kept(ParkingOperator, Format, () => Compose(

                   ParkingOperator.ToJSON(IncludeChildArrays: false),

                   [ Array(ParkingOperator.PropertyKeys.ParkingGarages,         ParkingOperator.ParkingGarages,         value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ParkingOperator.PropertyKeys.ParkingSpaces,          ParkingOperator.ParkingSpaces,          value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ParkingOperator.PropertyKeys.ParkingSensors,         ParkingOperator.ParkingSensors,         value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ParkingOperator.PropertyKeys.ParkingSpaceTemplates,  ParkingOperator.ParkingSpaceTemplates,  value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ParkingOperator.PropertyKeys.ParkingSpaceGroups,     ParkingOperator.ParkingSpaceGroups,     value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)),
                     Array(ParkingOperator.PropertyKeys.ParkingProducts,        ParkingOperator.ParkingProducts,        value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ],

                   Format));

        #endregion

        #region (private) Of(ChargingPool,            Format)

        private static Representation Of(ChargingPool  ChargingPool,
                                         ETagFormat    Format)

            => KeptBoth(ChargingPool, Format, () => JSONOf(ChargingPool), (json, format) => Compose(json, ChildArraysOf(ChargingPool, format), format));

        private static JObject JSONOf(ChargingPool ChargingPool)
            => ChargingPool.ToJSON(Embedded: true, IncludeChildArrays: false);

        private static ChildArray[] ChildArraysOf(ChargingPool  ChargingPool,
                                                  ETagFormat    Format)

            => [ Array(ChargingPool.PropertyKeys.ChargingStations, ChargingPool.ChargingStations, value => () => Of(value, Format)) ];

        #endregion

        #region (private) Of(ChargingStation,         Format)

        /// <summary>
        /// A charging station is kept as one piece, with its EVSEs: a change of an EVSE writes the few of its station.
        /// </summary>
        private static Representation Of(ChargingStation  ChargingStation,
                                         ETagFormat       Format)

            => KeptBoth(ChargingStation, Format, () => JSONOf(ChargingStation), (json, format) => Compose(json, ChildArraysOf(ChargingStation, format), format));

        private static JObject JSONOf(ChargingStation ChargingStation)
            => ChargingStation.ToJSON(Embedded: true, IncludeETags: false, ETagDigestEncoding: null, CustomChargingStationSerializer: null, IncludeChildArrays: false);

        private static ChildArray[] ChildArraysOf(ChargingStation  ChargingStation,
                                                  ETagFormat       Format)

            => [ Array(ChargingStation.PropertyKeys.EVSEs, ChargingStation.EVSEs, value => () => Leaf(value, () => value.ToJSON(Embedded: true), Format)) ];

        #endregion


        #region (internal) JSONWithChildArray(ChargingPool,    ChargingStations)

        /// <summary>
        /// The canonical JSON of the given charging pool as its operator embeds it, its charging stations, where it has
        /// any, written as the given value: its JSON content with the value in the place of the array of its charging
        /// stations (see JSONWithChildArray(Content, Value)).
        /// </summary>
        /// <param name="ChargingPool">A charging pool.</param>
        /// <param name="ChargingStations">What is written for its charging stations, null where it has none.</param>
        internal static Byte[] JSONWithChildArray(ChargingPool  ChargingPool,
                                                  JToken?       ChargingStations)

            => JSONWithChildArray(Kept(ChargingPool, ETagFormat.JSON, () => Compose(JSONOf(ChargingPool), ChildArraysOf(ChargingPool, ETagFormat.JSON), ETagFormat.JSON)),
                                  ChargingStations);

        #endregion

        #region (internal) JSONWithChildArray(ChargingStation, EVSEs)

        /// <summary>
        /// The canonical JSON of the given charging station as its pool embeds it, its EVSEs, where it has any, written as
        /// the given value: its JSON content with the value in the place of the array of its EVSEs (see
        /// JSONWithChildArray(Content, Value)).
        /// </summary>
        /// <param name="ChargingStation">A charging station.</param>
        /// <param name="EVSEs">What is written for its EVSEs, null where it has none.</param>
        internal static Byte[] JSONWithChildArray(ChargingStation  ChargingStation,
                                                  JToken?          EVSEs)

            => JSONWithChildArray(Kept(ChargingStation, ETagFormat.JSON, () => Compose(JSONOf(ChargingStation), ChildArraysOf(ChargingStation, ETagFormat.JSON), ETagFormat.JSON)),
                                  EVSEs);

        #endregion

        #region (private)  JSONWithChildArray(Content, Value)

        /// <summary>
        /// The given JSON content of an entity having one child array, with the given value in the place of that array:
        /// the bytes before the array, the canonical JSON of the value, the bytes after it. Canonical JSON writes a value
        /// in its place as it writes it alone, so these are the bytes of the entity's JSON having that value for the array,
        /// written without writing the rest of it once more. Without a value, the entity has no children and its content
        /// is the one piece of its own JSON.
        /// </summary>
        private static Byte[] JSONWithChildArray(Representation  Content,
                                                 JToken?         Value)
        {

            var pieces = Content.Pieces;

            if (Value is null)
            {

                if (pieces.Length != 1 || pieces[0] is not Byte[] own)
                    throw new InvalidOperationException("The content of an entity without children is the one piece of its own JSON!");

                return own;

            }

            if (pieces.Length < 5 || pieces[0] is not Byte[] before || pieces[^1] is not Byte[] after ||
                !ReferenceEquals(pieces[1], jsonArrayStart) || !ReferenceEquals(pieces[^2], jsonArrayEnd))
            {
                throw new InvalidOperationException("The content of an entity with children is its own JSON before and after one array of them!");
            }

            var value  = CanonicalJSON.ToUTF8Bytes(Value);
            var json   = new Byte[before.Length + value.Length + after.Length];

            before.CopyTo(json, 0);
            value. CopyTo(json, before.Length);
            after. CopyTo(json, before.Length + value.Length);

            return json;

        }

        #endregion


        #region (private) Array(Name, Children, RepresentationOf)

        private static ChildArray Array<T>(String                               Name,
                                           IEnumerable<T>                       Children,
                                           Func<T, Func<Representation>>        RepresentationOf)

            => new (Name, [ .. Children.Select(RepresentationOf) ]);

        #endregion

        #region (private) Leaf(Child, JSON, Format)

        /// <summary>
        /// The content of a child without child arrays: its JSON as its parent embeds it, kept with it.
        /// </summary>
        private static Representation Leaf(Object         Child,
                                           Func<JObject>  JSON,
                                           ETagFormat     Format)
        {

            var entry = entries.GetValue(Child, _ => new Entry());

            if (Volatile.Read(ref Format == ETagFormat.JSON ? ref entry.JSON : ref entry.CBOR) is Representation kept)
                return kept;

            // Its JSON written once for both formats: the ETags of a version name both (ETag.cs).
            var json  = JSON();
            var asJSON  = Volatile.Read(ref entry.JSON) ?? new Representation([ Serialize(json, ETagFormat.JSON) ]);
            var asCBOR  = Volatile.Read(ref entry.CBOR) ?? new Representation([ Serialize(json, ETagFormat.CBOR) ]);

            Volatile.Write(ref entry.JSON, asJSON);
            Volatile.Write(ref entry.CBOR, asCBOR);

            return Format == ETagFormat.JSON ? asJSON : asCBOR;

        }

        #endregion

        #region (internal) LeafJSON(Child, JSON)

        /// <summary>
        /// The canonical JSON of the given child without child arrays, as its parent embeds it, kept as its content is:
        /// written once for its content and its effective tree leaf.
        /// </summary>
        /// <param name="Child">A child without child arrays, e.g. an EVSE.</param>
        /// <param name="JSON">Its JSON, as its parent embeds it (ToJSON(Embedded: true)).</param>
        internal static Byte[] LeafJSON(Object         Child,
                                        Func<JObject>  JSON)

            => (Byte[]) Leaf(Child, JSON, ETagFormat.JSON).Pieces[0];

        #endregion

        #region (private) Compose(JSON, ChildArrays, Format)

        /// <summary>
        /// The content of an entity of the given JSON without its child arrays: those having children take their places,
        /// as the entity writes only those having children.
        /// </summary>
        private static Representation Compose(JObject                  JSON,
                                              IReadOnlyList<ChildArray>  ChildArrays,
                                              ETagFormat               Format)
        {

            var arrays   = ChildArrays.Where(childArray => childArray.Children.Length > 0).ToArray();
            var markers  = new Byte[arrays.Length][];

            for (var i = 0; i < arrays.Length; i++)
            {
                var marker  = $"\u0001wwcp-poi-child-array-{markerNonce}-{i}\u0001";
                JSON[arrays[i].Name] = marker;
                markers[i]  = Serialize(new JValue(marker), Format);
            }

            var bytes      = Serialize(JSON, Format);
            var positions  = new (Int32 Position, Int32 Array)[arrays.Length];

            for (var i = 0; i < arrays.Length; i++)
            {

                var position = bytes.AsSpan().IndexOf(markers[i]);

                // A marker is a text no content has: it names a random number of this process.
                if (position < 0 || bytes.AsSpan(position + 1).IndexOf(markers[i]) >= 0)
                    throw new InvalidOperationException($"The marker of the child array '{arrays[i].Name}' is not found exactly once in the content!");

                positions[i] = (position, i);

            }

            System.Array.Sort(positions);

            var pieces  = new List<Object>();
            var start   = 0;

            foreach (var (position, index) in positions)
            {

                pieces.Add(bytes[start..position]);

                var children = arrays[index].Children;

                if (Format == ETagFormat.JSON)
                {

                    pieces.Add(jsonArrayStart);

                    for (var i = 0; i < children.Length; i++)
                    {
                        if (i > 0)
                            pieces.Add(jsonComma);
                        pieces.Add(children[i]());
                    }

                    pieces.Add(jsonArrayEnd);

                }

                else
                {

                    pieces.Add(CBORArrayHead(children.Length));

                    foreach (var child in children)
                        pieces.Add(child());

                }

                start = position + markers[index].Length;

            }

            pieces.Add(bytes[start..]);

            return new Representation([ .. pieces ]);

        }

        #endregion

        #region (private) Serialize(JSON, Format)

        /// <summary>
        /// The canonical JSON, or the deterministic CBOR of the keys and values, of the given JSON.
        /// </summary>
        private static Byte[] Serialize(JToken      JSON,
                                        ETagFormat  Format)

            => Format == ETagFormat.JSON
                   ? CanonicalJSON.ToUTF8Bytes(JSON)
                   : CBORJSON.ToCBOR(JSON).ToByteArray(CBORWriterOptions.Canonical);

        #endregion

        #region (private) CBORArrayHead(Length)

        /// <summary>
        /// The head of a CBOR array of the given length, in its shortest form (RFC 8949, section 4.2.1).
        /// </summary>
        private static Byte[] CBORArrayHead(Int32 Length)
        {

            if (Length < 24)
                return [ (Byte) (0x80 | Length) ];

            if (Length <= Byte.MaxValue)
                return [ 0x98, (Byte) Length ];

            if (Length <= UInt16.MaxValue)
            {
                var head = new Byte[3];
                head[0] = 0x99;
                BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(1), (UInt16) Length);
                return head;
            }

            var longHead = new Byte[5];
            longHead[0] = 0x9A;
            BinaryPrimitives.WriteUInt32BigEndian(longHead.AsSpan(1), (UInt32) Length);
            return longHead;

        }

        #endregion

        #region (private) Append(Hash, Representation) / Write(Stream, Representation)

        private static void Append(IncrementalHash  Hash,
                                   Representation   Representation)
        {
            foreach (var piece in Representation.Pieces)
            {
                if (piece is Byte[] bytes)
                    Hash.AppendData(bytes);
                else
                    Append(Hash, (Representation) piece);
            }
        }

        private static void Write(Stream          Stream,
                                  Representation  Representation)
        {
            foreach (var piece in Representation.Pieces)
            {
                if (piece is Byte[] bytes)
                    Stream.Write(bytes);
                else
                    Write(Stream, (Representation) piece);
            }
        }

        #endregion

        #region (private) KeptBoth(Entity, Format, JSON, Compose)

        /// <summary>
        /// The content of the given entity having child arrays in the given format, calculated with the one of the other
        /// format from one JSON of it, as the JSON and the CBOR ETags of a version are calculated together (ETag.cs):
        /// Compose writes the same markers into it for both. Where the other one is kept already, it is calculated alone.
        /// Concurrent callers may calculate it both, with the same result.
        /// </summary>
        private static Representation KeptBoth(Object                                     Entity,
                                               ETagFormat                                 Format,
                                               Func<JObject>                              JSON,
                                               Func<JObject, ETagFormat, Representation>  Compose)
        {

            var entry     = entries.GetValue(Entity, _ => new Entry());
            var keptJSON  = Volatile.Read(ref entry.JSON);
            var keptCBOR  = Volatile.Read(ref entry.CBOR);

            if ((Format == ETagFormat.JSON ? keptJSON : keptCBOR) is Representation kept)
                return kept;

            var json  = JSON();

            keptJSON ??= Compose(json, ETagFormat.JSON);
            keptCBOR ??= Compose(json, ETagFormat.CBOR);

            Volatile.Write(ref entry.JSON, keptJSON);
            Volatile.Write(ref entry.CBOR, keptCBOR);

            return Format == ETagFormat.JSON ? keptJSON : keptCBOR;

        }

        #endregion

        #region (private) Kept(Entity, Format, Calculate)

        /// <summary>
        /// The content of the given entity, calculated once: concurrent callers may calculate it both, with the same result.
        /// </summary>
        private static Representation Kept(Object                Entity,
                                           ETagFormat            Format,
                                           Func<Representation>  Calculate)
        {

            var entry = entries.GetValue(Entity, _ => new Entry());

            if (Format == ETagFormat.JSON)
            {
                if (Volatile.Read(ref entry.JSON) is Representation json)
                    return json;
                var calculated = Calculate();
                Volatile.Write(ref entry.JSON, calculated);
                return calculated;
            }

            if (Volatile.Read(ref entry.CBOR) is Representation cbor)
                return cbor;

            var calculatedCBOR = Calculate();
            Volatile.Write(ref entry.CBOR, calculatedCBOR);
            return calculatedCBOR;

        }

        #endregion

    }

}

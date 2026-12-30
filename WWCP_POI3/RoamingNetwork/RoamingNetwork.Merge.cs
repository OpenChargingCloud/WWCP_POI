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

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The deterministic three-way merge of two versions of a roaming network with their common ancestor.
    /// </summary>
    /// <remarks>
    /// Every entity a change set can address is compared on its own, by its type and identification, property by property,
    /// without its embedded children and without its last change: a property only one of them changed takes that change,
    /// a property both changed alike takes it once, and a property both changed differently conflicts.
    /// An entity only one of them added or removed is added or removed, unless the other one changed it.
    /// The merge is written as a change set leading from the left version to the merge, applied without signatures:
    /// whoever has the three versions calculates the very same change set, and so the very same merge commit.
    /// </remarks>
    public sealed partial class RoamingNetwork
    {

        #region (internal) MergeEntity

        /// <summary>
        /// The key of an entity, as the merge finds it in every version: its entity type and its identification,
        /// compared as its identification type compares them, e.g. an e-mobility provider 'DE-ABC' as 'DE*ABC',
        /// most without case; a text its type does not read, ordinally. An identification unique within its parent only,
        /// as of a model within its manufacturer, is paired with the one of its parent.
        /// </summary>
        /// <param name="Type">The entity type.</param>
        /// <param name="Id">The typed identification, or the text its type does not read.</param>
        internal readonly record struct MergeKey(String  Type,
                                                 Object  Id)
        {

            /// <summary>
            /// The key of the entity of the given type with the given identification.
            /// </summary>
            /// <param name="Type">An entity type.</param>
            /// <param name="Id">The text of its identification.</param>
            /// <param name="Parent">The key of the entity embedding it.</param>
            internal static MergeKey Of(String     Type,
                                        String     Id,
                                        MergeKey?  Parent   = null)

                => With(Type, TypedId(Type, Id) ?? Id, Parent);

            /// <summary>
            /// The key of the entity of the given type with the given typed identification, or text its type does not read.
            /// </summary>
            /// <param name="Type">An entity type.</param>
            /// <param name="Id">Its typed identification, or the text its type does not read.</param>
            /// <param name="Parent">The key of the entity embedding it.</param>
            internal static MergeKey With(String     Type,
                                          Object     Id,
                                          MergeKey?  Parent)

                => new (Type,
                        UniqueInParent.Contains(Type) && Parent is MergeKey parent
                            ? (parent.Id, Id)
                            : Id);

        }

        /// <summary>
        /// An entity of a version, as the merge compares it.
        /// </summary>
        /// <remarks>
        /// One of a version read of its immutable entities writes what the merge compares of it only where it is asked
        /// for: an entity the versions share is the very same one (IsKeptAs), and is not written at all.
        /// </remarks>
        internal sealed class MergeEntity
        {

            private readonly Object?      source;
            private readonly MergeShape?  shape;
            private readonly Object?      typedId;
            private readonly Boolean      ownOnly;
            private          String?      id;
            private          JObject?     own;
            private          JObject?     full;

            /// <summary>
            /// Its entity type.
            /// </summary>
            internal String     Type    { get; }

            /// <summary>
            /// Its identification, as this version writes it.
            /// </summary>
            internal String     Id

                => id ??= typedId!.ToString()!;

            /// <summary>
            /// The key of the entity embedding it, unless it is the roaming network itself.
            /// </summary>
            internal MergeKey?  Parent  { get; }

            /// <summary>
            /// Its key, as the merge finds it in every version.
            /// </summary>
            internal MergeKey   Key     { get; }

            /// <summary>
            /// Its properties, without its identification, its embedded children and its last change.
            /// </summary>
            internal JObject    Own

                => own ??= OwnOf(shape!, source!);

            /// <summary>
            /// Its complete JSON representation, with its embedded children; of an entity of a virtual merge base, its own
            /// properties.
            /// </summary>
            internal JObject    Full

                => full ??= ownOnly
                                ? Own
                                : shape!.Embedded(source!);

            /// <summary>
            /// An entity of the given properties, e.g. of a virtual merge base.
            /// </summary>
            /// <param name="Type">Its entity type.</param>
            /// <param name="Id">Its identification, as this version writes it.</param>
            /// <param name="Parent">The key of the entity embedding it, unless it is the roaming network itself.</param>
            /// <param name="Own">Its properties, without its identification, its embedded children and its last change.</param>
            /// <param name="Full">Its complete JSON representation, with its embedded children.</param>
            internal MergeEntity(String     Type,
                                 String     Id,
                                 MergeKey?  Parent,
                                 JObject    Own,
                                 JObject    Full)
            {
                this.Type    = Type;
                this.id      = Id;
                this.Parent  = Parent;
                this.own     = Own;
                this.full    = Full;
                this.Key     = MergeKey.Of(Type, Id, Parent);
            }

            /// <summary>
            /// The given immutable entity of the given type, of a version.
            /// </summary>
            /// <param name="Type">Its entity type.</param>
            /// <param name="Parent">The key of the entity embedding it, unless it is the roaming network itself.</param>
            /// <param name="Shape">The shape of its type.</param>
            /// <param name="Source">The entity.</param>
            internal MergeEntity(String      Type,
                                 MergeKey?   Parent,
                                 MergeShape  Shape,
                                 Object      Source)
            {
                this.Type     = Type;
                this.typedId  = Shape.Id(Source);
                this.Parent   = Parent;
                this.shape    = Shape;
                this.source   = Source;
                this.Key      = MergeKey.With(Type, typedId, Parent);
            }

            private MergeEntity(MergeEntity Entity)
            {
                this.Type     = Entity.Type;
                this.typedId  = Entity.typedId;
                this.id       = Entity.id;
                this.Parent   = Entity.Parent;
                this.Key      = Entity.Key;
                this.shape    = Entity.shape;
                this.source   = Entity.source;
                this.own      = Entity.own;
                this.ownOnly  = true;
            }

            /// <summary>
            /// The given entity as an entity of a virtual merge base has it: its own properties, as its full JSON as well.
            /// </summary>
            /// <param name="Entity">An entity of a version.</param>
            internal static MergeEntity OwnOnly(MergeEntity Entity)

                => Entity.source is not null
                       ? new MergeEntity(Entity)
                       : new MergeEntity(Entity.Type, Entity.Id, Entity.Parent, Entity.Own, Entity.Own);

            /// <summary>
            /// Whether the given entity is the very same one under the same parent, in another version: the same immutable
            /// entity, kept by both, so that neither changed what it holds as its own.
            /// </summary>
            /// <param name="Other">An entity of another version.</param>
            internal Boolean IsKeptAs(MergeEntity? Other)

                => source is not null &&
                   Other  is not null &&
                   ReferenceEquals(source, Other.source) &&
                   Parent == Other.Parent;

        }

        #endregion

        #region (internal) MergeBase

        /// <summary>
        /// The merge base of two versions, as the merge compares it: the version of their best common ancestor,
        /// or a virtual one, several best common ancestors merged one after the other.
        /// </summary>
        /// <remarks>
        /// A virtual merge base never conflicts: where the common ancestors conflict, it has a conflict marker
        /// instead, { "@conflict": { base?, left?, right? } }, as a value or as the only property of an entity.
        /// It equals no value of a version, so that the merge conflicts there, unless both versions have the same.
        /// </remarks>
        internal sealed class MergeBase
        {

            /// <summary>
            /// Its entities, by their type and identification.
            /// </summary>
            internal Dictionary<MergeKey, MergeEntity>  Entities  { get; }

            private MergeBase(Dictionary<MergeKey, MergeEntity> Entities)
            {
                this.Entities = Entities;
            }

            /// <summary>
            /// The given version as a merge base.
            /// </summary>
            /// <param name="Version">The version of the best common ancestor.</param>
            internal static MergeBase Of(RoamingNetwork Version)

                => new (Flatten(Version));

            /// <summary>
            /// The virtual merge base of the left and the right one, merged with their own merge base, without conflicts.
            /// </summary>
            /// <param name="Base">The merge base of the left and the right one.</param>
            /// <param name="Left">A common ancestor, or the virtual merge base of the ones before.</param>
            /// <param name="Right">The next common ancestor.</param>
            internal static MergeBase Virtual(MergeBase  Base,
                                              MergeBase  Left,
                                              MergeBase  Right)

                => new (MergeVirtual(Base.Entities, Left.Entities, Right.Entities));

        }

        #endregion

        #region Data

        /// <summary>
        /// The property of a conflict marker of a virtual merge base: where its common ancestors conflict.
        /// </summary>
        public const String ConflictMarkerProperty = "@conflict";

        /// <summary>
        /// The embedded children whose identifications are unique within their parent only: every change of them names it.
        /// </summary>
        private static readonly ImmutableHashSet<String> UniqueInParent = [
            nameof(ChargingStationModel),
            nameof(EnergyMeterModel)
        ];

        /// <summary>
        /// What the merge reads of an entity of a type: its typed identification, its JSON without its child arrays and as its
        /// parent embeds it, and its child arrays a change set addresses on their own, each with its JSON key, entity type
        /// and children.
        /// </summary>
        internal sealed record MergeShape(Func<Object, Object>                                                 Id,
                                         Func<Object, JObject>                                                WithoutChildren,
                                         Func<Object, JObject>                                                Embedded,
                                         (String Key, String Type, Func<Object, IEnumerable<Object>> Of)[]  Children);

        private static MergeShape Leaf<T>(Func<T, Object>   Id,
                                          Func<T, JObject>  Embedded)

            => new (entity => Id((T) entity),
                    entity => Embedded((T) entity),
                    entity => Embedded((T) entity),
                    []);

        private static MergeShape Parent<T>(Func<T, Object>                                                      Id,
                                            Func<T, JObject>                                                     WithoutChildren,
                                            Func<T, JObject>                                                     Embedded,
                                            params (String Key, String Type, Func<T, IEnumerable<Object>> Of)[]  Children)

            => new (entity => Id((T) entity),
                    entity => WithoutChildren((T) entity),
                    entity => Embedded((T) entity),
                    [ .. Children.Select(child => (child.Key, child.Type, (Func<Object, IEnumerable<Object>>) (entity => child.Of((T) entity)))) ]);

        /// <summary>
        /// The shapes of the entity types a change set can address, by their type, in the order a roaming network writes
        /// them: each as its parent embeds it, and without its child arrays as its content is composed of them
        /// (POIContentRepresentations).
        /// </summary>
        private static readonly Dictionary<String, MergeShape> MergeShapes = new () {

            { nameof(RoamingNetwork),                    Parent<RoamingNetwork>(
                                                             roamingNetwork => roamingNetwork.Id,
                                                             roamingNetwork => roamingNetwork.ToJSON(Embedded:                                 false,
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
                                                             roamingNetwork => roamingNetwork.ToJSON(IncludeETags: false),
                                                             (PropertyKeys.Operator,                          nameof(RoamingNetworkOperator),            roamingNetwork => roamingNetwork.Operator is RoamingNetworkOperator networkOperator ? [ networkOperator ] : []),
                                                             (PropertyKeys.ChargingStationOperators,          nameof(ChargingStationOperator),           roamingNetwork => roamingNetwork.ChargingStationOperators),
                                                             (PropertyKeys.ChargingStationManufacturers,      nameof(ChargingStationManufacturer),       roamingNetwork => roamingNetwork.ChargingStationManufacturers),
                                                             (PropertyKeys.EMobilityProviders,                nameof(EMobilityProvider),                 roamingNetwork => roamingNetwork.EMobilityProviders),
                                                             (PropertyKeys.GridOperators,                     nameof(GridOperator),                      roamingNetwork => roamingNetwork.GridOperators),
                                                             (PropertyKeys.ParkingOperators,                  nameof(ParkingOperator),                   roamingNetwork => roamingNetwork.ParkingOperators),
                                                             (PropertyKeys.EnergyMeterManufacturers,          nameof(EnergyMeterManufacturer),           roamingNetwork => roamingNetwork.EnergyMeterManufacturers),
                                                             (PropertyKeys.TransparencySoftwareManufacturers, nameof(TransparencySoftwareManufacturer),  roamingNetwork => roamingNetwork.TransparencySoftwareManufacturers),
                                                             (PropertyKeys.ConformityAssessmentBodies,        nameof(ConformityAssessmentBody),          roamingNetwork => roamingNetwork.ConformityAssessmentBodies),
                                                             (PropertyKeys.CalibrationLaboratories,           nameof(CalibrationLaboratory),             roamingNetwork => roamingNetwork.CalibrationLaboratories)) },

            { nameof(ChargingStationOperator),           Parent<ChargingStationOperator>(
                                                             chargingStationOperator => chargingStationOperator.Id,
                                                             chargingStationOperator => chargingStationOperator.ToJSON(Embedded:                                 true,
                                                                                                                       ExpandChargingPoolIds:                    InfoStatus.ShowIdOnly,
                                                                                                                       ExpandChargingStationIds:                 InfoStatus.ShowIdOnly,
                                                                                                                       ExpandEVSEIds:                            InfoStatus.ShowIdOnly,
                                                                                                                       ExpandBrandIds:                           InfoStatus.ShowIdOnly,
                                                                                                                       ExpandDataLicenses:                       InfoStatus.Expanded,
                                                                                                                       CustomChargingStationOperatorSerializer:  null,
                                                                                                                       IncludeChildArrays:                       false),
                                                             chargingStationOperator => chargingStationOperator.ToJSON(Embedded:                                 true,
                                                                                                                       ExpandChargingPoolIds:                    InfoStatus.ShowIdOnly,
                                                                                                                       ExpandChargingStationIds:                 InfoStatus.ShowIdOnly,
                                                                                                                       ExpandEVSEIds:                            InfoStatus.ShowIdOnly,
                                                                                                                       ExpandBrandIds:                           InfoStatus.ShowIdOnly,
                                                                                                                       ExpandDataLicenses:                       InfoStatus.Expanded,
                                                                                                                       CustomChargingStationOperatorSerializer:  null),
                                                             (ChargingStationOperator.PropertyKeys.ChargingTariffTemplates,   nameof(ChargingTariffTemplate),   chargingStationOperator => chargingStationOperator.ChargingTariffTemplates),
                                                             (ChargingStationOperator.PropertyKeys.ChargingTariffs,           nameof(ChargingTariff),           chargingStationOperator => chargingStationOperator.ChargingTariffs),
                                                             (ChargingStationOperator.PropertyKeys.EVSETemplates,             nameof(EVSETemplate),             chargingStationOperator => chargingStationOperator.EVSETemplates),
                                                             (ChargingStationOperator.PropertyKeys.ChargingStationTemplates,  nameof(ChargingStationTemplate),  chargingStationOperator => chargingStationOperator.ChargingStationTemplates),
                                                             (ChargingStationOperator.PropertyKeys.ChargingPoolTemplates,     nameof(ChargingPoolTemplate),     chargingStationOperator => chargingStationOperator.ChargingPoolTemplates),
                                                             (ChargingStationOperator.PropertyKeys.EnergyMeterTemplates,      nameof(EnergyMeterTemplate),      chargingStationOperator => chargingStationOperator.EnergyMeterTemplates),
                                                             (ChargingStationOperator.PropertyKeys.ChargingPools,             nameof(ChargingPool),             chargingStationOperator => chargingStationOperator.ChargingPools),
                                                             (ChargingStationOperator.PropertyKeys.EVSEGroups,                nameof(EVSEGroup),                chargingStationOperator => chargingStationOperator.EVSEGroups),
                                                             (ChargingStationOperator.PropertyKeys.ChargingStationGroups,     nameof(ChargingStationGroup),     chargingStationOperator => chargingStationOperator.ChargingStationGroups),
                                                             (ChargingStationOperator.PropertyKeys.ChargingPoolGroups,        nameof(ChargingPoolGroup),        chargingStationOperator => chargingStationOperator.ChargingPoolGroups),
                                                             (ChargingStationOperator.PropertyKeys.ChargingTariffGroups,      nameof(ChargingTariffGroup),      chargingStationOperator => chargingStationOperator.ChargingTariffGroups),
                                                             (ChargingStationOperator.PropertyKeys.EnergyMeterGroups,         nameof(EnergyMeterGroup),         chargingStationOperator => chargingStationOperator.EnergyMeterGroups),
                                                             (ChargingStationOperator.PropertyKeys.ChargingTariffOffers,      nameof(ChargingTariffOffer),      chargingStationOperator => chargingStationOperator.ChargingTariffOffers),
                                                             (ChargingStationOperator.PropertyKeys.ParkingSpaces,             nameof(ParkingSpace),             chargingStationOperator => chargingStationOperator.ParkingSpaces)) },

            { nameof(ChargingStationManufacturer),       Parent<ChargingStationManufacturer>(
                                                             manufacturer => manufacturer.Id,
                                                             manufacturer => manufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),
                                                             manufacturer => manufacturer.ToJSON(Embedded: true),
                                                             (ChargingStationManufacturer.PropertyKeys.Models,  nameof(ChargingStationModel),  manufacturer => manufacturer.Models)) },

            { nameof(EnergyMeterManufacturer),           Parent<EnergyMeterManufacturer>(
                                                             manufacturer => manufacturer.Id,
                                                             manufacturer => manufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),
                                                             manufacturer => manufacturer.ToJSON(Embedded: true),
                                                             (EnergyMeterManufacturer.PropertyKeys.Models,  nameof(EnergyMeterModel),  manufacturer => manufacturer.Models)) },

            { nameof(TransparencySoftwareManufacturer),  Parent<TransparencySoftwareManufacturer>(
                                                             manufacturer => manufacturer.Id,
                                                             manufacturer => manufacturer.ToJSON(Embedded: true, IncludeChildArrays: false),
                                                             manufacturer => manufacturer.ToJSON(Embedded: true),
                                                             (TransparencySoftwareManufacturer.PropertyKeys.TransparencySoftware,  nameof(TransparencySoftware),  manufacturer => manufacturer.TransparencySoftware)) },

            { nameof(ConformityAssessmentBody),          Parent<ConformityAssessmentBody>(
                                                             body => body.Id,
                                                             body => body.ToJSON(Embedded: true, IncludeChildArrays: false),
                                                             body => body.ToJSON(Embedded: true),
                                                             (ConformityAssessmentBody.PropertyKeys.Certificates,  nameof(ConformityCertificate),  body => body.Certificates)) },

            { nameof(ChargingPool),                      Parent<ChargingPool>(
                                                             chargingPool => chargingPool.Id,
                                                             chargingPool => chargingPool.ToJSON(Embedded: true, IncludeChildArrays: false),
                                                             chargingPool => chargingPool.ToJSON(Embedded: true),
                                                             (ChargingPool.PropertyKeys.ChargingStations,  nameof(ChargingStation),  chargingPool => chargingPool.ChargingStations)) },

            { nameof(ChargingStation),                   Parent<ChargingStation>(
                                                             chargingStation => chargingStation.Id,
                                                             chargingStation => chargingStation.ToJSON(Embedded: true, IncludeETags: false, ETagDigestEncoding: null, CustomChargingStationSerializer: null, IncludeChildArrays: false),
                                                             chargingStation => chargingStation.ToJSON(Embedded: true),
                                                             (ChargingStation.PropertyKeys.EVSEs,  nameof(EVSE),  chargingStation => chargingStation.EVSEs)) },

            { nameof(EMobilityProvider),                 Parent<EMobilityProvider>(
                                                             provider => provider.Id,
                                                             provider => provider.ToJSON(Embedded: true, IncludeETags: false, ETagDigestEncoding: null, CustomEMobilityProviderSerializer: null, IncludeChildArrays: false),
                                                             provider => provider.ToJSON(Embedded: true),
                                                             (EMobilityProvider.PropertyKeys.EVSEGroups,             nameof(EVSEGroup),             provider => provider.EVSEGroups),
                                                             (EMobilityProvider.PropertyKeys.ChargingStationGroups,  nameof(ChargingStationGroup),  provider => provider.ChargingStationGroups),
                                                             (EMobilityProvider.PropertyKeys.ChargingPoolGroups,     nameof(ChargingPoolGroup),     provider => provider.ChargingPoolGroups),
                                                             (EMobilityProvider.PropertyKeys.ChargingTariffOffers,   nameof(ChargingTariffOffer),   provider => provider.ChargingTariffOffers)) },

            { nameof(GridOperator),                      Parent<GridOperator>(
                                                             gridOperator => gridOperator.Id,
                                                             gridOperator => gridOperator.ToJSON(IncludeChildArrays: false),
                                                             gridOperator => gridOperator.ToJSON(Embedded: true),
                                                             (GridOperator.PropertyKeys.EnergyMeterTemplates,  nameof(EnergyMeterTemplate),  gridOperator => gridOperator.EnergyMeterTemplates),
                                                             (GridOperator.PropertyKeys.GridConnectionPoints,  nameof(GridConnectionPoint),  gridOperator => gridOperator.GridConnectionPoints),
                                                             (GridOperator.PropertyKeys.EnergyMeterGroups,     nameof(EnergyMeterGroup),     gridOperator => gridOperator.EnergyMeterGroups)) },

            { nameof(ParkingOperator),                   Parent<ParkingOperator>(
                                                             parkingOperator => parkingOperator.Id,
                                                             parkingOperator => parkingOperator.ToJSON(IncludeChildArrays: false),
                                                             parkingOperator => parkingOperator.ToJSON(Embedded: true),
                                                             (ParkingOperator.PropertyKeys.ParkingGarages,         nameof(ParkingGarage),         parkingOperator => parkingOperator.ParkingGarages),
                                                             (ParkingOperator.PropertyKeys.ParkingSpaceTemplates,  nameof(ParkingSpaceTemplate),  parkingOperator => parkingOperator.ParkingSpaceTemplates),
                                                             (ParkingOperator.PropertyKeys.ParkingSpaces,          nameof(ParkingSpace),          parkingOperator => parkingOperator.ParkingSpaces),
                                                             (ParkingOperator.PropertyKeys.ParkingSensors,         nameof(ParkingSensor),         parkingOperator => parkingOperator.ParkingSensors),
                                                             (ParkingOperator.PropertyKeys.ParkingSpaceGroups,     nameof(ParkingSpaceGroup),     parkingOperator => parkingOperator.ParkingSpaceGroups),
                                                             (ParkingOperator.PropertyKeys.ParkingProducts,        nameof(ParkingProduct),        parkingOperator => parkingOperator.ParkingProducts)) },

            { nameof(RoamingNetworkOperator),            Leaf<RoamingNetworkOperator>  (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(CalibrationLaboratory),             Leaf<CalibrationLaboratory>   (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingTariffTemplate),            Leaf<ChargingTariffTemplate>  (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingTariff),                    Leaf<ChargingTariff>          (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EVSETemplate),                      Leaf<EVSETemplate>            (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingStationTemplate),           Leaf<ChargingStationTemplate> (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingPoolTemplate),              Leaf<ChargingPoolTemplate>    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EnergyMeterTemplate),               Leaf<EnergyMeterTemplate>     (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EVSEGroup),                         Leaf<EVSEGroup>               (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingStationGroup),              Leaf<ChargingStationGroup>    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingPoolGroup),                 Leaf<ChargingPoolGroup>       (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingTariffGroup),               Leaf<ChargingTariffGroup>     (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EnergyMeterGroup),                  Leaf<EnergyMeterGroup>        (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingTariffOffer),               Leaf<ChargingTariffOffer>     (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingSpace),                      Leaf<ParkingSpace>            (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ChargingStationModel),              Leaf<ChargingStationModel>    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EnergyMeterModel),                  Leaf<EnergyMeterModel>        (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(TransparencySoftware),              Leaf<TransparencySoftware>    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ConformityCertificate),             Leaf<ConformityCertificate>   (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(EVSE),                              Leaf<EVSE>                    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(GridConnectionPoint),               Leaf<GridConnectionPoint>     (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingGarage),                     Leaf<ParkingGarage>           (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingSpaceTemplate),              Leaf<ParkingSpaceTemplate>    (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingSensor),                     Leaf<ParkingSensor>           (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingSpaceGroup),                 Leaf<ParkingSpaceGroup>       (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) },
            { nameof(ParkingProduct),                    Leaf<ParkingProduct>          (entity => entity.Id, entity => entity.ToJSON(Embedded: true)) }

        };

        /// <summary>
        /// The embedded children a change set addresses on their own: their JSON key and entity type, by the entity type embedding them.
        /// A key holds an array of them, or, as the roaming network operator, one.
        /// </summary>
        private static readonly Dictionary<String, (String Key, String Type)[]> MergeChildren = MergeShapes.
                                                                                                    Where (shape => shape.Value.Children.Length > 0).
                                                                                                    ToDictionary(shape => shape.Key,
                                                                                                                 shape => shape.Value.Children.Select(child => (child.Key, child.Type)).ToArray());

        /// <summary>
        /// The embedded children of the given entity type a change set addresses on their own: their JSON key and entity type.
        /// </summary>
        /// <param name="Type">An entity type.</param>
        internal static IReadOnlyList<(String Key, String Type)> ChildrenOf(String Type)

            => MergeChildren.TryGetValue(Type, out var children)
                   ? children
                   : [];

        /// <summary>
        /// The properties of the roaming network itself a change set can update or remove.
        /// </summary>
        private static readonly ImmutableHashSet<String> ChangeableNetworkProperties = [
            BasePropertyKeys.Name,
            BasePropertyKeys.Description,
            BasePropertyKeys.DataSource,
            BasePropertyKeys.DataLicenses,
            PropertyKeys.    TreeHashAlgorithms,
            PropertyKeys.    URLs,
            BasePropertyKeys.CustomData
        ];

        #endregion


        #region (static) TryMerge(Base, Left, Right, ChangeSetId, out Merge, out ChangeSet, out Conflicts)

        /// <summary>
        /// Try to merge the right version into the left one, with their common ancestor as the base.
        /// The change set leads from the left version to the merge; its creation is the latest last change of both,
        /// so that everyone merging the same versions calculates the same change set.
        /// </summary>
        /// <param name="Base">The common ancestor.</param>
        /// <param name="Left">The left version, the one the change set is applied to.</param>
        /// <param name="Right">The right version.</param>
        /// <param name="ChangeSetId">The identification of the change set of the merge.</param>
        /// <param name="Merge">The merged version.</param>
        /// <param name="ChangeSet">The change set leading from the left version to the merge.</param>
        /// <param name="Conflicts">The conflicts, when they can not be merged.</param>
        public static Boolean TryMerge(RoamingNetwork                                                  Base,
                                       RoamingNetwork                                                  Left,
                                       RoamingNetwork                                                  Right,
                                       ChangeSet_Id                                                    ChangeSetId,
                                       [NotNullWhen(true)]  out RoamingNetwork?                        Merge,
                                       [NotNullWhen(true)]  out RoamingNetworkChangeSet?               ChangeSet,
                                       out IReadOnlyList<RoamingNetworkMergeConflict>                  Conflicts)

            => TryMerge(MergeBase.Of(Base),
                        Left,
                        Right,
                        ChangeSetId,
                        out Merge,
                        out ChangeSet,
                        out Conflicts);


        /// <summary>
        /// Try to merge the right version into the left one, with the given merge base: the version of their
        /// best common ancestor, or a virtual one of several.
        /// </summary>
        /// <param name="Base">The merge base.</param>
        /// <param name="Left">The left version, the one the change set is applied to.</param>
        /// <param name="Right">The right version.</param>
        /// <param name="ChangeSetId">The identification of the change set of the merge.</param>
        /// <param name="Merge">The merged version.</param>
        /// <param name="ChangeSet">The change set leading from the left version to the merge.</param>
        /// <param name="Conflicts">The conflicts, when they can not be merged.</param>
        internal static Boolean TryMerge(MergeBase                                                       Base,
                                         RoamingNetwork                                                  Left,
                                         RoamingNetwork                                                  Right,
                                         ChangeSet_Id                                                    ChangeSetId,
                                         [NotNullWhen(true)]  out RoamingNetwork?                        Merge,
                                         [NotNullWhen(true)]  out RoamingNetworkChangeSet?               ChangeSet,
                                         out IReadOnlyList<RoamingNetworkMergeConflict>                  Conflicts)
        {

            Merge      = null;
            ChangeSet  = null;

            var conflicts  = new List<RoamingNetworkMergeConflict>();
            var changes    = MergeChanges(Base.Entities, Flatten(Left), Flatten(Right), conflicts);

            if (conflicts.Count > 0)
            {
                Conflicts = conflicts;
                return false;
            }

            var createdAt = new[] { Left.LastChangeDate, Right.LastChangeDate }.Max();

            var pending   = new RoamingNetworkChangeSet(ChangeSetId,
                                                        Left.Id,
                                                        createdAt,
                                                        [ .. changes ],
                                                        Left.CalcChangeSetETags(),
                                                        Left.CalcChangeSetETags(),
                                                        ImmutableI18NString.Create(Languages.en, "Merge"));

            if (!Left.TryApplyChanges(pending, AsHeld: true, out var merge, out var changesWithOldValues, out var applyError))
            {
                Conflicts = [ new RoamingNetworkMergeConflict(RoamingNetworkMergeConflictKind.InvalidResult,
                                                              nameof(RoamingNetwork),
                                                              Left.Id.ToString(),
                                                              null,
                                                              null,
                                                              null,
                                                              null,
                                                              applyError) ];
                return false;
            }

            merge.ShareRuntimeOfMerged(Left, Right);

            // The ETags of the merged version, its effectiveTree ETags as well; its change set names those of its representations.
            var mergeETags = merge.CalcETags();

            ChangeSet  = new RoamingNetworkChangeSet(pending.Id,
                                                     pending.RoamingNetworkId,
                                                     pending.CreatedAt,
                                                     changesWithOldValues,
                                                     pending.BeforeETags,
                                                     [ .. mergeETags.Where(eTag => eTag.Format != ETagFormat.EffectiveTree) ],
                                                     pending.Description);
            Merge      = merge;
            Conflicts  = [];
            return true;

        }

        #endregion

        #region (internal) TryApplyKnown(ChangeSet, out RoamingNetwork, out ErrorResponse)

        /// <summary>
        /// Apply a change set checked before, e.g. one of a commit of a history whose version is calculated again,
        /// or the change set of a merge calculated by TryMerge, without checking the signatures of its owners, nor what the
        /// whole network must keep after it (TryApplyChanges, CheckedBefore): it must fit this version by its before ETags
        /// and its preconditions, and lead to its after ETags.
        /// </summary>
        internal Boolean TryApplyKnown(RoamingNetworkChangeSet                   ChangeSet,
                                       [NotNullWhen(true)]  out RoamingNetwork?  RoamingNetwork,
                                       [NotNullWhen(false)] out String?          ErrorResponse)
        {

            RoamingNetwork = null;

            if (!MatchETags(ChangeSet.BeforeETags, this, out var beforeError))
            {
                ErrorResponse = $"The merge does not fit this version: {beforeError}";
                return false;
            }

            if (!TryCheckPreconditions(ChangeSet.Preconditions, out var preconditionError))
            {
                ErrorResponse = $"The change set does not fit this version: {preconditionError}";
                return false;
            }

            if (!TryApplyChanges(ChangeSet, AsHeld: false, out var result, out _, out ErrorResponse, CheckedBefore: true))
                return false;

            result.CalcETags();

            if (!MatchETags(ChangeSet.AfterETags, result, out var afterError))
            {
                ErrorResponse = $"The result does not match the merge: {afterError}";
                return false;
            }

            RoamingNetwork = result;
            return true;

        }

        #endregion


        #region (private static) Flatten(RoamingNetwork)

        /// <summary>
        /// The entities of the given version, in the order of its JSON representation: parents before their children.
        /// </summary>
        /// <remarks>
        /// Read of its immutable entities, not of its JSON representation: what the merge compares of an entity is written
        /// only where it is asked for, and an entity another version shares is the very same one (MergeEntity.IsKeptAs).
        /// A version is flattened at the cost of walking it, not of writing it.
        /// </remarks>
        private static Dictionary<MergeKey, MergeEntity> Flatten(RoamingNetwork RoamingNetwork)
        {

            var entities = new Dictionary<MergeKey, MergeEntity>();

            void Walk(String     Type,
                      Object     Entity,
                      MergeKey?  Parent)
            {

                var shape   = MergeShapes[Type];
                var entity  = new MergeEntity(Type, Parent, shape, Entity);

                entities[entity.Key] = entity;

                foreach (var (_, childType, children) in shape.Children)
                    foreach (var child in children(Entity))
                        Walk(childType, child, entity.Key);

            }

            Walk(nameof(RoamingNetwork), RoamingNetwork, null);

            return entities;

        }

        /// <summary>
        /// The properties of the given entity of the given shape, without its identification, its embedded children and its
        /// last change.
        /// </summary>
        private static JObject OwnOf(MergeShape  Shape,
                                     Object      Entity)
        {

            var own = Shape.WithoutChildren(Entity);

            // The roaming network operator is written with the roaming network, and is a child of its own.
            foreach (var (key, _, _) in Shape.Children)
                own.Remove(key);

            // Its identification is its key: another spelling of it is the same entity.
            own.Remove(BasePropertyKeys.Id);
            own.Remove(BasePropertyKeys.LastChange);
            own.Remove(BasePropertyKeys.ETags);

            return own;

        }

        #endregion

        #region (private static) MergeChanges(Base, Left, Right, Conflicts)

        /// <summary>
        /// The changes leading from the left version to the merge, or the conflicts.
        /// </summary>
        private static List<RoamingNetworkChange> MergeChanges(Dictionary<MergeKey, MergeEntity>  Base,
                                                               Dictionary<MergeKey, MergeEntity>  Left,
                                                               Dictionary<MergeKey, MergeEntity>  Right,
                                                               List<RoamingNetworkMergeConflict>                  Conflicts)
        {

            var adds      = new List<RoamingNetworkChange>();
            var updates   = new List<RoamingNetworkChange>();
            var replaces  = new List<RoamingNetworkChange>();
            var removes   = new List<RoamingNetworkChange>();

            var added     = new HashSet<MergeKey>();
            var removed   = new HashSet<MergeKey>();
            var replaced  = new HashSet<MergeKey>();

            // Copies: a conflict outlives the merge, and what it gives out is nothing of the versions it compared.
            void Conflict(RoamingNetworkMergeConflictKind Kind, MergeEntity Entity, String? PropertyName, JToken? BaseValue, JToken? LeftValue, JToken? RightValue, String Description)
                => Conflicts.Add(new (Kind, Entity.Type, Entity.Id, PropertyName, BaseValue?.DeepClone(), LeftValue?.DeepClone(), RightValue?.DeepClone(), Description));

            Boolean UnderAny(MergeEntity Entity, HashSet<MergeKey> Keys, Dictionary<MergeKey, MergeEntity> Version)
            {
                var parent = Entity.Parent;
                while (parent.HasValue)
                {
                    if (Keys.Contains(parent.Value))
                        return true;
                    parent = Version.TryGetValue(parent.Value, out var parentEntity) ? parentEntity.Parent : null;
                }
                return false;
            }

            // The left entities in their order, then those only the right one has, then those only the base had.
            var keys = Left.Keys.
                           Concat(Right.Keys.Where(key => !Left.ContainsKey(key))).
                           Concat(Base. Keys.Where(key => !Left.ContainsKey(key) && !Right.ContainsKey(key))).
                           ToArray();

            foreach (var key in keys)
            {

                Base. TryGetValue(key, out var b);
                Left. TryGetValue(key, out var l);
                Right.TryGetValue(key, out var r);

                // The very same entity in all three, under the same parent: nothing to merge of its own, and what it
                // embeds is compared on its own. Most of a large roaming network is kept so, and costs no comparison.
                if (l is not null && l.IsKeptAs(r) && l.IsKeptAs(b))
                    continue;

                #region Removed by both, or only by the left one

                if (l is null && r is null)
                    continue;

                if (l is null)
                {

                    // Added by the right one only.
                    if (b is null)
                    {

                        var parentKept = r!.Parent is not MergeKey parent ||
                                         (Left.ContainsKey(parent) && !removed.Contains(parent)) ||
                                         added.Contains(parent);

                        if (!parentKept)
                        {
                            Conflict(RoamingNetworkMergeConflictKind.DeleteModify, r, null, null, null, r.Full,
                                     $"The right version adds the {r.Type} '{r.Id}' to the {r.Parent!.Value.Type} '{r.Parent!.Value.Id}' the left version removed!");
                            continue;
                        }

                        added.Add(key);

                        if (!UnderAny(r, added, Right))
                            adds.Add(RoamingNetworkChange.Add(r.Type, r.Id, (JObject) r.Full.DeepClone(), ParentType(r), ParentId(r, Right)));

                        continue;

                    }

                    // Removed by the left one: fine, unless the right one changed it.
                    if (r!.Parent != b.Parent || !POIJSON.SameValue(r.Own, b.Own))
                        Conflict(RoamingNetworkMergeConflictKind.DeleteModify, r, null, b.Full, null, r.Full,
                                 $"The left version removed the {r.Type} '{r.Id}' the right version changed!");

                    continue;

                }

                #endregion

                #region Removed by the right one

                if (r is null)
                {

                    // Added by the left one only: kept, unless the right one removed what it was added to.
                    if (b is null)
                    {
                        if (UnderAny(l, removed, Left))
                            Conflict(RoamingNetworkMergeConflictKind.DeleteModify, l, null, null, l.Full, null,
                                     $"The left version adds the {l.Type} '{l.Id}' to the {l.Parent!.Value.Type} '{l.Parent!.Value.Id}' the right version removed!");
                        continue;
                    }

                    if (l.Parent != b.Parent || !POIJSON.SameValue(l.Own, b.Own))
                    {
                        Conflict(RoamingNetworkMergeConflictKind.DeleteModify, l, null, b.Full, l.Full, null,
                                 $"The right version removed the {l.Type} '{l.Id}' the left version changed!");
                        continue;
                    }

                    removed.Add(key);

                    if (!UnderAny(l, removed, Left))
                        removes.Add(Removal(l, Left));

                    continue;

                }

                #endregion

                #region In both: under a replaced, added or removed parent, nothing to do on its own

                if (UnderAny(l, replaced, Left) || UnderAny(r, replaced, Right))
                    continue;

                #endregion

                #region Moved to another parent

                if (l.Parent != r.Parent)
                {

                    // Moved by the right one, and the left one did not touch it: replaced as the right one has it.
                    if (b is not null && l.Parent == b.Parent && SameSubtree(l, b, Left, Base))
                    {
                        replaced.Add(key);
                        replaces.Add(Removal(l, Left));
                        replaces.Add(RoamingNetworkChange.Add(r.Type, r.Id, (JObject) r.Full.DeepClone(), ParentType(r), ParentId(r, Right)));
                        continue;
                    }

                    // Moved by the left one, and the right one did not touch it: kept.
                    if (b is not null && r.Parent == b.Parent && POIJSON.SameValue(r.Own, b.Own))
                        continue;

                    Conflict(RoamingNetworkMergeConflictKind.Moved, l, null, b?.Full, l.Full, r.Full,
                             $"The {l.Type} '{l.Id}' is under different parents!");
                    continue;

                }

                #endregion

                #region Conflicted in the virtual merge base: as a whole

                // Its common ancestors conflict at it: the versions conflict, unless both have it the same; neither
                // property by property nor element by element, as an absent property of the marker is no value of theirs.
                if (IsConflicted(b))
                {

                    if (!POIJSON.SameValue(l.Own, r.Own))
                        Conflict(RoamingNetworkMergeConflictKind.DifferentValues, l, null, b!.Own, l.Own, r.Own,
                                 $"The common ancestors of both versions conflict at the {l.Type} '{l.Id}', and the versions have it differently!");

                    continue;

                }

                #endregion

                #region Property by property

                var target         = (JObject) l.Own.DeepClone();
                var conflicting    = false;
                var propertyNames  = l.Own.Properties().Select(property => property.Name).
                                         Union(r.Own.Properties().Select(property => property.Name)).
                                         Union(b?.Own.Properties().Select(property => property.Name) ?? []).
                                         ToArray();

                foreach (var propertyName in propertyNames)
                {

                    var bv = b?.Own[propertyName];
                    var lv = l. Own[propertyName];
                    var rv = r. Own[propertyName];

                    if (Same(lv, rv) || Same(rv, bv))
                        continue;

                    if (Same(lv, bv))
                    {
                        if (rv is null)
                            target.Remove(propertyName);
                        else
                            target[propertyName] = rv.DeepClone();
                        continue;
                    }

                    // Both changed an array of identified elements: element by element.
                    if (b is not null && TryMergeElements(propertyName, bv, lv, rv, out var mergedValue))
                    {
                        if (mergedValue is null)
                            target.Remove(propertyName);
                        else
                            target[propertyName] = mergedValue;
                        continue;
                    }

                    conflicting = true;

                    Conflict(b is null ? RoamingNetworkMergeConflictKind.AddAdd : RoamingNetworkMergeConflictKind.DifferentValues,
                             l, propertyName, bv, lv, rv,
                             b is null
                                 ? $"Both versions added the {l.Type} '{l.Id}', with different values of '{propertyName}'!"
                                 : $"Both versions changed '{propertyName}' of the {l.Type} '{l.Id}' differently!");

                }

                if (conflicting || POIJSON.SameValue(target, l.Own))
                    continue;

                var differing     = target.Properties().Select(property => property.Name).
                                        Union(l.Own.Properties().Select(property => property.Name)).
                                        Where(propertyName => !Same(target[propertyName], l.Own[propertyName])).
                                        ToArray();

                var changeable    = ChangeableProperties(l.Type);

                if (differing.All(changeable.Contains))
                {
                    foreach (var propertyName in differing)
                        updates.AddRange(PropertyChanges(l.Type, l.Id, propertyName, l.Own[propertyName], target[propertyName]).
                                             Select(change => InParent(change, l, Left)));
                    continue;
                }

                // E.g. removed and added again by the right one: replaced as the right one has it, unless the left one changed it.
                if (b is not null && l.Type is not (nameof(RoamingNetwork) or nameof(RoamingNetworkOperator)) && POIJSON.SameValue(target, r.Own) && SameSubtree(l, b, Left, Base))
                {
                    replaced.Add(key);
                    replaces.Add(Removal(l, Left));
                    replaces.Add(RoamingNetworkChange.Add(r.Type, r.Id, (JObject) r.Full.DeepClone(), ParentType(r), ParentId(r, Right)));
                    continue;
                }

                Conflict(RoamingNetworkMergeConflictKind.DifferentValues, l, differing.First(propertyName => !changeable.Contains(propertyName)),
                         b?.Own, l.Own, r.Own,
                         $"The {l.Type} '{l.Id}' can not be merged property by property!");

                #endregion

            }

            // Added first, so that what is changed or kept can name it; removed last.
            return [ .. adds, .. updates, .. replaces, .. removes ];

        }

        #endregion

        #region (private static) MergeVirtual(Base, Left, Right)

        /// <summary>
        /// The entities of the virtual merge base of the left and the right ones, merged with their merge base
        /// as a three-way merge does, but with a conflict marker where they conflict:
        /// a property both changed differently has it as its value; an entity one removed and the other changed,
        /// or one both moved, or moved by one and changed by the other, has it as its only property.
        /// </summary>
        private static Dictionary<MergeKey, MergeEntity> MergeVirtual(Dictionary<MergeKey, MergeEntity>  Base,
                                                                                      Dictionary<MergeKey, MergeEntity>  Left,
                                                                                      Dictionary<MergeKey, MergeEntity>  Right)
        {

            static Boolean Unchanged(MergeEntity Entity, MergeEntity BaseEntity)
                => Entity.Parent == BaseEntity.Parent && POIJSON.SameValue(Entity.Own, BaseEntity.Own);

            static MergeEntity Conflicted(MergeEntity Entity, MergeEntity? BaseEntity, MergeEntity? LeftEntity, MergeEntity? RightEntity)
            {
                var own = ConflictMarker(BaseEntity?.Own, LeftEntity?.Own, RightEntity?.Own);
                return new MergeEntity(Entity.Type, Entity.Id, Entity.Parent, own, own);
            }

            var entities  = new Dictionary<MergeKey, MergeEntity>();

            var keys      = Left.Keys.
                                Concat(Right.Keys.Where(key => !Left.ContainsKey(key))).
                                ToArray();

            foreach (var key in keys)
            {

                Base. TryGetValue(key, out var b);
                Left. TryGetValue(key, out var l);
                Right.TryGetValue(key, out var r);

                // Only one of them has it: added by it, removed by the other one, or removed by one and changed by the other.
                if (l is null || r is null)
                {

                    var one = (l ?? r)!;

                    if (b is null)
                        entities[key] = one;

                    else if (!Unchanged(one, b))
                        entities[key] = Conflicted(one, b, l, r);

                    continue;

                }

                if (l.Parent != r.Parent)
                {

                    entities[key] = b is not null && Unchanged(l, b) ? r
                                  : b is not null && Unchanged(r, b) ? l
                                  : Conflicted(l, b, l, r);

                    continue;

                }

                // Conflicted in their own merge base: as a whole, unless both have it the same.
                if (IsConflicted(b))
                {

                    entities[key] = POIJSON.SameValue(l.Own, r.Own)
                                        ? l
                                        : Conflicted(l, b, l, r);

                    continue;

                }

                // The very same entity in both: its properties as it has them, as property by property would take them.
                if (l.IsKeptAs(r))
                {
                    entities[key] = MergeEntity.OwnOnly(l);
                    continue;
                }

                var own            = new JObject();
                var propertyNames  = l.Own.Properties().Select(property => property.Name).
                                         Union(r.Own.Properties().Select(property => property.Name)).
                                         Union(b?.Own.Properties().Select(property => property.Name) ?? []).
                                         ToArray();

                foreach (var propertyName in propertyNames)
                {

                    var bv     = b?.Own[propertyName];
                    var lv     = l. Own[propertyName];
                    var rv     = r. Own[propertyName];

                    var value  = Same(lv, rv) || Same(rv, bv)                                            ? lv
                               : Same(lv, bv)                                                            ? rv
                               : b is not null && TryMergeElements(propertyName, bv, lv, rv, out var merged)  ? merged
                               : ConflictMarker(bv, lv, rv);

                    if (value is not null)
                        own.Add(propertyName, value.DeepClone());

                }

                entities[key] = new MergeEntity(l.Type, l.Id, l.Parent, own, own);

            }

            return entities;

        }

        #endregion

        #region (private static) IsConflicted(Entity)

        /// <summary>
        /// Whether the given entity of a virtual merge base is a conflict marker as a whole: its common ancestors conflict at it.
        /// </summary>
        private static Boolean IsConflicted(MergeEntity? Entity)

            => Entity?.Own[ConflictMarkerProperty] is not null;

        #endregion

        #region (private static) ConflictMarker(Base, Left, Right)

        /// <summary>
        /// The conflict marker of a virtual merge base: { "@conflict": { base?, left?, right? } }, absent values left out.
        /// </summary>
        private static JObject ConflictMarker(JToken?  Base,
                                              JToken?  Left,
                                              JToken?  Right)
        {

            var conflict = new JObject();

            if (Base  is not null)
                conflict.Add(RoamingNetworkMergeConflict.PropertyKeys.Base,   Base. DeepClone());

            if (Left  is not null)
                conflict.Add(RoamingNetworkMergeConflict.PropertyKeys.Left,   Left. DeepClone());

            if (Right is not null)
                conflict.Add(RoamingNetworkMergeConflict.PropertyKeys.Right,  Right.DeepClone());

            return new JObject(new JProperty(ConflictMarkerProperty, conflict));

        }

        #endregion

        #region (private static) TryMergeElements(PropertyName, Base, Left, Right, out Merged)

        /// <summary>
        /// Merge a property both versions changed differently element by element, when it is an array of
        /// identified elements (see POIElements.TryMerge). The keys of a party, the templates of a member and the tree hash
        /// algorithms of a roaming network, whose order is content, are merged as a whole.
        /// </summary>
        private static Boolean TryMergeElements(String       PropertyName,
                                                JToken?      Base,
                                                JToken?      Left,
                                                JToken?      Right,
                                                out JToken?  Merged)
        {

            Merged = null;

            return !POIPartyKeys.IsKeyProperty(PropertyName) &&
                   PropertyName != POIElements.TemplateIdsProperty &&
                   PropertyName != PropertyKeys.TreeHashAlgorithms &&
                   PropertyName != PropertyKeys.URLs &&
                   POIElements.TryMerge(PropertyName, Base, Left, Right, out Merged);

        }

        #endregion

        #region (private static) PropertyChanges(EntityType, EntityId, PropertyName, Value, NewValue)

        /// <summary>
        /// The changes of a property leading from the value of the left version to the merged one: element by element,
        /// where they can be (see POIElements.Diff), the keys of a party, the templates of a member, the tree hash
        /// algorithms and the URLs of the roaming network as a whole; without old values,
        /// so that they get the values they find.
        /// </summary>
        private static IEnumerable<RoamingNetworkChange> PropertyChanges(String   EntityType,
                                                                         String   EntityId,
                                                                         String   PropertyName,
                                                                         JToken?  Value,
                                                                         JToken?  NewValue)
        {

            if (POIPartyKeys.IsKeyProperty(PropertyName) || PropertyName == POIElements.TemplateIdsProperty || PropertyName == PropertyKeys.TreeHashAlgorithms || PropertyName == PropertyKeys.URLs)
                return [ NewValue is not null
                             ? RoamingNetworkChange.UpdateProperty(EntityType, EntityId, PropertyName, null, NewValue.DeepClone())
                             : RoamingNetworkChange.RemoveProperty(EntityType, EntityId, PropertyName) ];

            return POIElements.Diff(EntityType, EntityId, PropertyName, Value, NewValue).
                               Select(change => change.WithoutOldValue());

        }

        #endregion

        #region (private static) Same(Value1, Value2)

        /// <summary>
        /// Whether the given values are equal; null means absent.
        /// </summary>
        private static Boolean Same(JToken? Value1, JToken? Value2)

            => Value1 is null
                   ? Value2 is null
                   : Value2 is not null && POIJSON.SameValue(Value1, Value2);

        #endregion

        #region (private static) SameSubtree(Entity, BaseEntity, Version, BaseVersion)

        /// <summary>
        /// Whether the given entity and everything it embeds is as in the base version, but for its last changes.
        /// </summary>
        private static Boolean SameSubtree(MergeEntity                                         Entity,
                                           MergeEntity                                         BaseEntity,
                                           Dictionary<MergeKey, MergeEntity>  Version,
                                           Dictionary<MergeKey, MergeEntity>  BaseVersion)
        {

            static IEnumerable<MergeEntity> Subtree(MergeEntity Root, Dictionary<MergeKey, MergeEntity> Version)

                => Version.Values.Where(entity => {
                       var parent = entity.Parent;
                       while (parent.HasValue)
                       {
                           if (parent.Value == Root.Key)
                               return true;
                           parent = Version.TryGetValue(parent.Value, out var parentEntity) ? parentEntity.Parent : null;
                       }
                       return false;
                   });

            if (!POIJSON.SameValue(Entity.Own, BaseEntity.Own))
                return false;

            var subtree      = Subtree(Entity,     Version).    ToDictionary(entity => entity.Key);
            var baseSubtree  = Subtree(BaseEntity, BaseVersion).ToDictionary(entity => entity.Key);

            return subtree.Count == baseSubtree.Count &&
                   subtree.All(entry => baseSubtree.TryGetValue(entry.Key, out var baseEntity) &&
                                        entry.Value.Parent == baseEntity.Parent &&
                                        POIJSON.SameValue(entry.Value.Own, baseEntity.Own));

        }

        #endregion

        #region (private static) ParentId(Entity, Version)

        /// <summary>
        /// The identification of the entity embedding the given one, as the given version writes it.
        /// </summary>
        private static String? ParentId(MergeEntity                         Entity,
                                        Dictionary<MergeKey, MergeEntity>  Version)

            => Entity.Parent is MergeKey parent
                   ? Version.TryGetValue(parent, out var parentEntity)
                         ? parentEntity.Id
                         : parent.Id.ToString()
                   : null;

        #endregion

        #region (private static) TypedId(EntityType, EntityId)

        /// <summary>
        /// The identification of the given entity type the given text names, compared as its type compares it;
        /// null for a text its type does not read.
        /// </summary>
        private static Object? TypedId(String  EntityType,
                                       String  EntityId)
        {

            Object? id = EntityType switch {
                nameof(RoamingNetwork)                   => RoamingNetwork_Id.                 TryParse(EntityId, out var roamingNetworkId)  ? roamingNetworkId  : null,
                nameof(RoamingNetworkOperator)           => RoamingNetworkOperator_Id.         TryParse(EntityId, out var networkOperatorId) ? networkOperatorId : null,
                nameof(ChargingStationOperator)          => ChargingStationOperator_Id.        TryParse(EntityId, out var operatorId)        ? operatorId        : null,
                nameof(ChargingStationManufacturer)      => ChargingStationManufacturer_Id.    TryParse(EntityId, out var manufacturerId)    ? manufacturerId    : null,
                nameof(ChargingStationModel)             => ChargingStationModel_Id.           TryParse(EntityId, out var stationModelId)    ? stationModelId    : null,
                nameof(EMobilityProvider)                => EMobilityProvider_Id.              TryParse(EntityId, out var providerId)        ? providerId        : null,
                nameof(GridOperator)                     => GridOperator_Id.                   TryParse(EntityId, out var gridOperatorId)    ? gridOperatorId    : null,
                nameof(ParkingOperator)                  => ParkingOperator_Id.                TryParse(EntityId, out var parkingOperatorId) ? parkingOperatorId : null,
                nameof(EnergyMeterManufacturer)          => EnergyMeterManufacturer_Id.        TryParse(EntityId, out var meterMakerId)      ? meterMakerId      : null,
                nameof(EnergyMeterModel)                 => EnergyMeterModel_Id.               TryParse(EntityId, out var meterModelId)      ? meterModelId      : null,
                nameof(TransparencySoftwareManufacturer) => TransparencySoftwareManufacturer_Id.TryParse(EntityId, out var softwareMakerId)  ? softwareMakerId   : null,
                nameof(TransparencySoftware)             => TransparencySoftware_Id.           TryParse(EntityId, out var softwareId)        ? softwareId        : null,
                nameof(ConformityAssessmentBody)         => ConformityAssessmentBody_Id.       TryParse(EntityId, out var bodyId)            ? bodyId            : null,
                nameof(CalibrationLaboratory)            => CalibrationLaboratory_Id.          TryParse(EntityId, out var laboratoryId)      ? laboratoryId      : null,
                nameof(ConformityCertificate)  => ConformityCertificate_Id.TryParse(EntityId, out var certificateId)     ? certificateId     : null,
                nameof(ChargingTariff)                   => ChargingTariff_Id.                 TryParse(EntityId, out var tariffId)          ? tariffId          : null,
                nameof(ChargingPool)                     => ChargingPool_Id.                   TryParse(EntityId, out var poolId)            ? poolId            : null,
                nameof(ChargingStation)                  => ChargingStation_Id.                TryParse(EntityId, out var stationId)         ? stationId         : null,
                nameof(EVSE)                             => EVSE_Id.                           TryParse(EntityId, out var evseId)            ? evseId            : null,
                nameof(EVSETemplate)                     => EVSETemplate_Id.                   TryParse(EntityId, out var evseTemplateId)    ? evseTemplateId    : null,
                nameof(ChargingStationTemplate)          => ChargingStationTemplate_Id.        TryParse(EntityId, out var stationTemplateId) ? stationTemplateId : null,
                nameof(ChargingPoolTemplate)             => ChargingPoolTemplate_Id.           TryParse(EntityId, out var poolTemplateId)    ? poolTemplateId    : null,
                nameof(ChargingTariffTemplate)           => ChargingTariffTemplate_Id.         TryParse(EntityId, out var tariffTemplateId)  ? tariffTemplateId  : null,
                nameof(EnergyMeterTemplate)              => EnergyMeterTemplate_Id.            TryParse(EntityId, out var meterTemplateId)   ? meterTemplateId   : null,
                nameof(EVSEGroup)                        => EVSEGroup_Id.                      TryParse(EntityId, out var evseGroupId)       ? evseGroupId       : null,
                nameof(ChargingStationGroup)             => ChargingStationGroup_Id.           TryParse(EntityId, out var stationGroupId)    ? stationGroupId    : null,
                nameof(ChargingPoolGroup)                => ChargingPoolGroup_Id.              TryParse(EntityId, out var poolGroupId)       ? poolGroupId       : null,
                nameof(ChargingTariffGroup)              => ChargingTariffGroup_Id.            TryParse(EntityId, out var tariffGroupId)     ? tariffGroupId     : null,
                nameof(GridConnectionPoint)              => GridConnectionPoint_Id.            TryParse(EntityId, out var pointId)           ? pointId           : null,
                nameof(EnergyMeterGroup)                 => EnergyMeterGroup_Id.               TryParse(EntityId, out var meterGroupId)      ? meterGroupId      : null,
                nameof(ChargingTariffOffer)              => ChargingTariffOffer_Id.            TryParse(EntityId, out var offerId)           ? offerId           : null,
                _                                        => ParkingId(EntityType, EntityId)
            };

            return id;

        }

        #endregion

        #region (private static) Removal(Entity, Version) / InParent(Change, Entity, Version)

        /// <summary>
        /// The removal of the given entity of the given version: naming its parent, where its identification is unique
        /// within it only.
        /// </summary>
        private static RoamingNetworkChange Removal(MergeEntity                        Entity,
                                                    Dictionary<MergeKey, MergeEntity>  Version)

            => UniqueInParent.Contains(Entity.Type)
                   ? RoamingNetworkChange.Remove(Entity.Type, Entity.Id, null, ParentType(Entity), ParentId(Entity, Version))
                   : RoamingNetworkChange.Remove(Entity.Type, Entity.Id);

        /// <summary>
        /// The given change of the given entity of the given version, naming its parent where its identification is unique
        /// within it only.
        /// </summary>
        private static RoamingNetworkChange InParent(RoamingNetworkChange               Change,
                                                     MergeEntity                        Entity,
                                                     Dictionary<MergeKey, MergeEntity>  Version)

            => UniqueInParent.Contains(Entity.Type) && ParentType(Entity) is String parentType && ParentId(Entity, Version) is String parentId
                   ? Change.WithParent(parentType, parentId)
                   : Change;

        #endregion

        #region (private static) ParentType(Entity)

        /// <summary>
        /// The parent type of an Add change: none for the parties and registries of the roaming network itself.
        /// </summary>
        private static String? ParentType(MergeEntity Entity)

            => Entity.Parent?.Type == nameof(RoamingNetwork)
                   ? null
                   : Entity.Parent?.Type;

        #endregion

        #region (private static) ChangeableProperties(EntityType)

        /// <summary>
        /// The properties a change set can update or remove, by the entity type.
        /// </summary>
        private static ImmutableHashSet<String> ChangeableProperties(String EntityType)

            => EntityType switch {
                   nameof(RoamingNetwork)                   => ChangeableNetworkProperties,
                   nameof(RoamingNetworkOperator)           => RoamingNetworkOperatorRegistry.         ChangeableProperties,
                   nameof(ChargingStationOperator)          => ChangeableOperatorProperties,
                   nameof(ChargingPool)                     => ChangeableChargingPoolProperties,
                   nameof(ChargingStation)                  => ChangeableChargingStationProperties,
                   nameof(EVSE)                             => ChangeableEVSEProperties,
                   nameof(ChargingTariff)                   => ChangeableChargingTariffProperties,
                   nameof(ChargingStationManufacturer)      => ManufacturerRegistry.                   ChangeableProperties,
                   nameof(ChargingStationModel)             => ChangeableChargingStationModelProperties,
                   nameof(EMobilityProvider)                => EMobilityProviderRegistry.              ChangeableProperties,
                   nameof(GridOperator)                     => GridOperatorRegistry.                   ChangeableProperties,
                   nameof(ParkingOperator)                  => ParkingOperatorRegistry.                ChangeableProperties,
                   nameof(EnergyMeterManufacturer)          => EnergyMeterManufacturerRegistry.        ChangeableProperties,
                   nameof(EnergyMeterModel)                 => ChangeableEnergyMeterModelProperties,
                   nameof(TransparencySoftwareManufacturer) => TransparencySoftwareManufacturerRegistry.ChangeableProperties,
                   nameof(TransparencySoftware)             => ChangeableTransparencySoftwareProperties,
                   nameof(ConformityAssessmentBody)         => ConformityAssessmentBodyRegistry.       ChangeableProperties,
                   nameof(CalibrationLaboratory)            => CalibrationLaboratoryRegistry.          ChangeableProperties,
                   nameof(ConformityCertificate)  => ChangeableConformityCertificateProperties,
                   nameof(ParkingGarage)                    => ChangeableParkingGarageProperties,
                   nameof(ParkingSpace)                     => ChangeableParkingSpaceProperties,
                   nameof(ParkingSensor)                    => ChangeableParkingSensorProperties,
                   nameof(ParkingSpaceTemplate)             => ChangeableParkingSpaceTemplateProperties,
                   nameof(ParkingSpaceGroup)                => ChangeableParkingSpaceGroupProperties,
                   nameof(ParkingProduct)                   => ChangeableParkingProductProperties,
                   nameof(GridConnectionPoint)              => ChangeableGridConnectionPointProperties,
                   nameof(EnergyMeterTemplate)              => ChangeableEnergyMeterTemplateProperties,
                   nameof(EnergyMeterGroup)                 => ChangeableEnergyMeterGroupProperties,
                   nameof(ChargingTariffOffer)              => ChangeableChargingTariffOfferProperties,
                   _ when ChangeableGroupProperties.TryGetValue(EntityType, out var groupProperties)
                                                            => groupProperties,
                   _ when ChangeableTemplateProperties.TryGetValue(EntityType, out var templateProperties)
                                                            => templateProperties,
                   _                                        => []
               };

        #endregion

        #region (private) ShareRuntimeOfMerged(Left, Right)

        /// <summary>
        /// Take the runtime status of the entities of the merge: of the right version for what only it has,
        /// of the left version for everything else.
        /// </summary>
        private void ShareRuntimeOfMerged(RoamingNetwork  Left,
                                          RoamingNetwork  Right)
        {

            // Only what is new in the merge: what it took from the left version unchanged is that version's, and may be listened to.
            foreach (var chargingStationOperator in chargingStationOperators)
            {

                Left.chargingStationOperators.TryGet(chargingStationOperator.Id, out var left);

                if (ReferenceEquals(chargingStationOperator, left))
                    continue;

                if (Right.chargingStationOperators.TryGet(chargingStationOperator.Id, out var right))
                    chargingStationOperator.ShareRuntimeOfAll(right);

                if (left is not null)
                    chargingStationOperator.ShareRuntimeOfAll(left);

            }

            foreach (var parkingOperator in parkingOperators)
            {

                Left.parkingOperators.TryGet(parkingOperator.Id, out var left);

                if (ReferenceEquals(parkingOperator, left))
                    continue;

                if (Right.parkingOperators.TryGet(parkingOperator.Id, out var right))
                    parkingOperator.ShareRuntimeOfAll(right);

                if (left is not null)
                    parkingOperator.ShareRuntimeOfAll(left);

            }

            foreach (var eMobilityProvider in eMobilityProviders)
            {

                Left.eMobilityProviders.TryGet(eMobilityProvider.Id, out var left);

                if (ReferenceEquals(eMobilityProvider, left))
                    continue;

                if (Right.eMobilityProviders.TryGet(eMobilityProvider.Id, out var right))
                    eMobilityProvider.ShareRuntimeOfAll(right);

                if (left is not null)
                    eMobilityProvider.ShareRuntimeOfAll(left);

            }

            foreach (var gridOperator in gridOperators)
            {

                Left.gridOperators.TryGet(gridOperator.Id, out var left);

                if (ReferenceEquals(gridOperator, left))
                    continue;

                if (Right.gridOperators.TryGet(gridOperator.Id, out var right))
                    gridOperator.ShareRuntimeOfAll(right);

                if (left is not null)
                    gridOperator.ShareRuntimeOfAll(left);

            }

            foreach (var manufacturer in chargingStationManufacturers)
                if (!Left.chargingStationManufacturers.Contains(manufacturer.Id) && Right.chargingStationManufacturers.TryGet(manufacturer.Id, out var right))
                    manufacturer.ShareRuntimeOf(right);

        }

        #endregion

    }

}

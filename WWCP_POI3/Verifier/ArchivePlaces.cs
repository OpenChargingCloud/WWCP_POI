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

using System.Collections.Immutable;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What embeds which entity in the versions of an archive segment, one after the other: that of its base, moved on by
    /// each change. So it tells what is below an entity that is erased, also what a change names without its parent, or an
    /// earlier commit of the segment added (SPECIFICATION.md, section 10.6; WWCP_POI.TS ArchivePlaces).
    /// </summary>
    /// <remarks>
    /// It applies no change: what the segment no longer says, as its base is pruned or a commit redacted already, or as the
    /// other side of a merge is not in it, stays unknown.
    /// </remarks>
    internal sealed class ArchivePlaces
    {

        #region (class) Place

        /// <summary>
        /// An entity of a version: what embeds it, and what it embeds.
        /// </summary>
        /// <param name="Type">Its entity type.</param>
        /// <param name="Id">Its identification.</param>
        /// <param name="Parent">What embeds it; null for a party, and where nothing given says it.</param>
        internal sealed class Place(String  Type,
                                    String  Id,
                                    Place?  Parent)
        {

            internal String          Type        { get; } = Type;
            internal String          Id          { get; } = Id;
            internal Place?          Parent      { get; } = Parent;
            internal HashSet<Place>  Children    { get; } = [];

        }

        #endregion

        #region Data

        /// <summary>
        /// The entity types that can embed an entity of a type, at any depth, by that type.
        /// </summary>
        private static readonly Dictionary<String, HashSet<String>>              embeddingTypes  = EmbeddingTypes();

        /// <summary>
        /// The entities of the version reached, by their type and identification.
        /// </summary>
        private readonly Dictionary<RoamingNetwork.MergeKey, HashSet<Place>>     current         = [];

        /// <summary>
        /// The entities of every version up to the one reached.
        /// </summary>
        private readonly Dictionary<RoamingNetwork.MergeKey, HashSet<Place>>     ever            = [];

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Begin with the version of the base of a segment.
        /// </summary>
        /// <param name="Base">The roaming network of the base, complete or pruned.</param>
        internal ArchivePlaces(JObject? Base)
        {
            if (Base is not null)
                EmbedChildren(null, nameof(RoamingNetwork), Base);
        }

        #endregion


        #region Apply(Change)

        /// <summary>
        /// Move on by the given change, and return the entity it changes, where it was before it and where it is after it:
        /// more than one place only where the change leaves open which of several of the same identification it means.
        /// </summary>
        /// <param name="Change">A change of a change set.</param>
        internal IReadOnlyList<Place> Apply(JObject Change)
        {

            if (TextOf(Change, RoamingNetworkChange.PropertyKeys.EntityType) is not String type ||
                TextOf(Change, RoamingNetworkChange.PropertyKeys.EntityId)   is not String id   ||
               !embeddingTypes.ContainsKey(type))
            {
                return [];
            }

            (String Type, String Id)? named = TextOf(Change, RoamingNetworkChange.PropertyKeys.ParentEntityType) is String parentType &&
                                              TextOf(Change, RoamingNetworkChange.PropertyKeys.ParentEntityId)   is String parentId
                                                  ? (parentType, parentId)
                                                  : null;

            var kind = TextOf(Change, RoamingNetworkChange.PropertyKeys.Kind);

            if (kind == nameof(RoamingNetworkChangeKind.Add))
                return [ Embed(ParentOf(type, id, named),
                               type,
                               id,
                               Change[RoamingNetworkChange.PropertyKeys.NewValue] as JObject) ];

            var places = Find(current, type, id).
                             Where(place => named is null ||
                                           (place.Parent is not null && IsNamed(place.Parent, named.Value.Type, named.Value.Id))).
                             ToArray();

            if (places.Length == 0)
                return [ new Place(type, id, named is null ? null : ParentOf(type, id, named)) ];

            if (kind == nameof(RoamingNetworkChangeKind.Remove))
                foreach (var place in places)
                    Remove(place);

            return places;

        }

        #endregion

        #region WasAtOrBelow(EntityType, EntityId, Type, Id)

        /// <summary>
        /// Whether an entity was, in any version of the segment up to the one reached, the given one or below it.
        /// </summary>
        /// <param name="EntityType">The type of the entity.</param>
        /// <param name="EntityId">The identification of the entity.</param>
        /// <param name="Type">The type of what is erased.</param>
        /// <param name="Id">The identification of what is erased.</param>
        internal Boolean WasAtOrBelow(String  EntityType,
                                      String  EntityId,
                                      String  Type,
                                      String  Id)
        {

            var places = Find(ever, EntityType, EntityId);

            return places.Count == 0
                       ? IsAtOrBelow(new Place(EntityType, EntityId, null), Type, Id)
                       : places.Any(place => IsAtOrBelow(place, Type, Id));

        }

        #endregion

        #region (static) IsAtOrBelow(Place, Type, Id)

        /// <summary>
        /// Whether an entity is the given one or below it. Where the segment no longer says what embeds it, it is taken as
        /// below whatever can embed it: what is erased must not be read on because the segment lost where it was. The operator
        /// an identification of infrastructure names still tells the infrastructure of two operators apart.
        /// </summary>
        /// <param name="Place">An entity.</param>
        /// <param name="Type">The type of what is erased.</param>
        /// <param name="Id">The identification of what is erased.</param>
        internal static Boolean IsAtOrBelow(Place   Place,
                                            String  Type,
                                            String  Id)
        {

            var topmost = Place;

            for (var at = Place; at is not null; at = at.Parent)
            {

                if (IsNamed(at, Type, Id))
                    return true;

                topmost = at;

            }

            if (!embeddingTypes.TryGetValue(topmost.Type, out var embedding) || !embedding.Contains(Type))
                return false;

            var operatorId  = OperatorNamedBy(topmost.Type, topmost.Id);
            var erased      = OperatorNamedBy(Type,         Id);

            return operatorId is null || erased is null || operatorId.Equals(erased);

        }

        #endregion

        #region (static) IsNamed(Type, Id, OtherType, OtherId)

        /// <summary>
        /// Whether both name the same entity, their identifications compared as their type compares them.
        /// </summary>
        internal static Boolean IsNamed(String  Type,
                                        String  Id,
                                        String  OtherType,
                                        String  OtherId)

            => Type == OtherType &&
               RoamingNetwork.MergeKey.Of(Type, Id) == RoamingNetwork.MergeKey.Of(OtherType, OtherId);

        private static Boolean IsNamed(Place   Place,
                                       String  Type,
                                       String  Id)

            => IsNamed(Place.Type, Place.Id, Type, Id);

        #endregion


        #region (private static) EmbeddingTypes()

        private static Dictionary<String, HashSet<String>> EmbeddingTypes()
        {

            var types = new Dictionary<String, HashSet<String>>();

            void Walk(String Type, ImmutableArray<String> Above)
            {
                foreach (var (_, childType) in RoamingNetwork.ChildrenOf(Type))
                {

                    if (!types.TryGetValue(childType, out var embedding))
                        types.Add(childType, embedding = []);

                    embedding.UnionWith(Above);
                    Walk(childType, Above.Add(childType));

                }
            }

            Walk(nameof(RoamingNetwork), []);

            return types;

        }

        #endregion

        #region (private static) OperatorNamedBy(Type, Id)

        /// <summary>
        /// The charging station operator the identification of one, or of its infrastructure, names.
        /// </summary>
        private static ChargingStationOperator_Id? OperatorNamedBy(String  Type,
                                                                   String  Id)

            => Type == nameof(ChargingStationOperator)
                   ? ChargingStationOperator_Id.TryParse(Id, out var operatorId) ? operatorId : null
                   : RoamingNetwork.OperatorNamedBy(Type, Id);

        #endregion

        #region (private static) TextOf(JSON, Property)

        private static String? TextOf(JObject  JSON,
                                      String   Property)

            => JSON[Property] is JValue { Type: JTokenType.String } text
                   ? text.Value<String>()
                   : null;

        #endregion

        #region (private static) Find(Places, Type, Id)

        private static IReadOnlyCollection<Place> Find(Dictionary<RoamingNetwork.MergeKey, HashSet<Place>>  Places,
                                                       String                                               Type,
                                                       String                                               Id)

            => Places.TryGetValue(RoamingNetwork.MergeKey.Of(Type, Id), out var found)
                   ? found
                   : [];

        #endregion

        #region (private) ParentOf(Type, Id, Named)

        /// <summary>
        /// What embeds an entity: what the change names as its parent, or the operator its identification names.
        /// </summary>
        private Place? ParentOf(String                     Type,
                                String                     Id,
                                (String Type, String Id)?  Named)

            => Named is not null
                   ? Find(current, Named.Value.Type, Named.Value.Id).FirstOrDefault() ?? Embed(null, Named.Value.Type, Named.Value.Id, null)
                   : RoamingNetwork.OperatorNamedBy(Type, Id) is ChargingStationOperator_Id operatorId
                         ? Find(current, nameof(ChargingStationOperator), operatorId.ToString()).FirstOrDefault()
                         : null;

        #endregion

        #region (private) Embed(Parent, Type, Id, JSON) / EmbedChildren(Parent, Type, JSON) / Remove(Place)

        private Place Embed(Place?    Parent,
                            String    Type,
                            String    Id,
                            JObject?  JSON)
        {

            var place = new Place(Type, Id, Parent);
            var key   = RoamingNetwork.MergeKey.Of(Type, Id);

            foreach (var places in new[] { current, ever })
            {

                if (!places.TryGetValue(key, out var known))
                    places.Add(key, known = []);

                known.Add(place);

            }

            Parent?.Children.Add(place);

            if (JSON is not null)
                EmbedChildren(place, Type, JSON);

            return place;

        }

        private void EmbedChildren(Place?   Parent,
                                   String   Type,
                                   JObject  JSON)
        {
            foreach (var (property, childType) in RoamingNetwork.ChildrenOf(Type))
                foreach (var child in EntitiesOf(JSON[property]))
                    if (TextOf(child, RoamingNetwork.BasePropertyKeys.Id) is String childId)
                        Embed(Parent, childType, childId, child);
        }

        /// <summary>
        /// The entities of a child array, given completely, or partially as leaves with the entity of each (8.2).
        /// </summary>
        private static IEnumerable<JObject> EntitiesOf(JToken? Children)

            => Children is JArray complete
                   ? complete.OfType<JObject>()
                   : Children is JObject pruned && pruned[POIEffectiveTree.LeavesProperty] is JArray leaves
                         ? leaves.OfType<JObject>().
                                  Select(leaf => leaf[POIEffectiveTree.EntityProperty]).
                                  OfType<JObject>()
                         : [];

        private void Remove(Place Place)
        {

            foreach (var child in Place.Children.ToArray())
                Remove(child);

            if (current.TryGetValue(RoamingNetwork.MergeKey.Of(Place.Type, Place.Id), out var known))
                known.Remove(Place);

            Place.Parent?.Children.Remove(Place);

        }

        #endregion

    }

}

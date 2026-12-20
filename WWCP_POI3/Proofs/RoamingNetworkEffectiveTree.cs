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

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The hash tree of one version of a roaming network with one hash algorithm (SPECIFICATION.md, section 8.2), with what
    /// proofs of its entities need: the skeletons of the roaming network and of its parties, and the digests of the
    /// children of their child arrays. The charging pools, charging stations and EVSEs below are calculated again for a
    /// proof: a pool is small, and the operator keeps the digests of all of them.
    /// </summary>
    public sealed partial class RoamingNetworkEffectiveTree
    {

        #region Data

        private readonly RoamingNetworkEffectiveMembers members;

        #endregion

        #region Properties

        /// <summary>
        /// The version.
        /// </summary>
        public RoamingNetwork     RoamingNetwork    { get; }

        /// <summary>
        /// The hash algorithm of the tree.
        /// </summary>
        public ETagHashAlgorithm  HashAlgorithm     { get; }

        /// <summary>
        /// The node of the roaming network, its root, with the nodes of its children.
        /// </summary>
        public POITreeNode        Root              { get; }

        /// <summary>
        /// The effectiveTree ETag of the version.
        /// </summary>
        public ETag               ETag
            => new (ETagFormat.EffectiveTree, HashAlgorithm, Root.Digest);

        #endregion

        #region Constructor(s)

        private RoamingNetworkEffectiveTree(RoamingNetwork                   RoamingNetwork,
                                            ETagHashAlgorithm                HashAlgorithm,
                                            POITreeNode                      Root,
                                            RoamingNetworkEffectiveMembers   Members)
        {

            this.RoamingNetwork  = RoamingNetwork;
            this.HashAlgorithm   = HashAlgorithm;
            this.Root            = Root;
            this.members         = Members;

        }

        #endregion


        #region (static) Of(RoamingNetwork, HashAlgorithm)

        /// <summary>
        /// The hash tree of the given version with the given hash algorithm, from the digests its entities keep: only what
        /// the versions before did not hash yet is hashed.
        /// </summary>
        /// <param name="RoamingNetwork">A version of a roaming network.</param>
        /// <param name="HashAlgorithm">The hash algorithm of the tree.</param>
        public static RoamingNetworkEffectiveTree Of(RoamingNetwork     RoamingNetwork,
                                                     ETagHashAlgorithm  HashAlgorithm)
        {

            return new RoamingNetworkEffectiveTree(RoamingNetwork,
                                                   HashAlgorithm,
                                                   POIEffectiveDigests.Root(RoamingNetwork, HashAlgorithm),
                                                   RoamingNetwork.EffectiveMembersOfTheContent());

        }

        #endregion


        #region RootProof(CommitId = null, Revision = null, Attestations = null)

        /// <summary>
        /// The proof of the root alone: the roaming network pruned, giving completely its own properties with its operator,
        /// its keys, its key statement and the certificates of its signing keys, every child array pruned. It proves the
        /// version as a whole, e.g. the head of a snapshot against a trust anchor (SPECIFICATION.md, section 10.5), and none
        /// of its entities.
        /// </summary>
        /// <param name="CommitId">The commit of the version, if known.</param>
        /// <param name="Revision">The revision of the commit, if known.</param>
        /// <param name="Attestations">The attestations of the version to embed.</param>
        public RoamingNetworkProof RootProof(RoamingNetworkCommit_Id?                 CommitId       = null,
                                             UInt64?                                  Revision       = null,
                                             IEnumerable<RoamingNetworkAttestation>?  Attestations   = null)

            => new (HashAlgorithm,
                    (JObject) Root.Skeleton.DeepClone(),
                    CommitId,
                    Revision,
                    [ .. (Attestations ?? []).Where(attestation => attestation.ETag.Equals(ETag)) ]);

        #endregion

        #region TryGetChargingStationProof(ChargingStationId, out Proof, out ErrorResponse, CommitId = null, Revision = null, Attestations = null)

        /// <summary>
        /// Try to make the proof of the given charging station (SPECIFICATION.md, section 8.4): the roaming network pruned,
        /// giving completely its own properties with its operator and keys, the skeletons of the station's operator and
        /// pool, the station with its EVSEs and their energy meters, the charging tariffs its EVSEs take, the manufacturers
        /// of the station and of its energy meters, the transparency software releases and certificates these name, the
        /// parking spaces the station names and the grid connection point of its pool.
        /// </summary>
        /// <param name="ChargingStationId">The identification of a charging station.</param>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="CommitId">The commit of the version, if known.</param>
        /// <param name="Revision">The revision of the commit, if known.</param>
        /// <param name="Attestations">The attestations of the version to embed.</param>
        /// <param name="ConformityAssessmentBodyIds">Conformity assessment bodies to include, as their certificates are.</param>
        /// <param name="CalibrationLaboratoryIds">Calibration laboratories to include completely, e.g. of the calibration certificates a verifier checks.</param>
        public Boolean TryGetChargingStationProof(ChargingStation_Id                                ChargingStationId,
                                                  [NotNullWhen(true)]  out RoamingNetworkProof?     Proof,
                                                  [NotNullWhen(false)] out String?                  ErrorResponse,
                                                  RoamingNetworkCommit_Id?                          CommitId                      = null,
                                                  UInt64?                                           Revision                      = null,
                                                  IEnumerable<RoamingNetworkAttestation>?           Attestations                  = null,
                                                  IEnumerable<ConformityAssessmentBody_Id>?         ConformityAssessmentBodyIds   = null,
                                                  IEnumerable<CalibrationLaboratory_Id>?            CalibrationLaboratoryIds      = null)
        {

            Proof = null;

            #region The charging station, its charging pool and its operator: the one its identification names first

            ChargingStationOperator? chargingStationOperator = null;

            IEnumerable<ChargingStationOperator> candidates = RoamingNetwork.TryGetChargingStationOperatorById(ChargingStationId.OperatorId, out var namedOperator)
                                                                  ? [ namedOperator, .. RoamingNetwork.ChargingStationOperators.Where(other => other.Id != namedOperator.Id) ]
                                                                  : RoamingNetwork.ChargingStationOperators;

            foreach (var candidate in candidates)
            {
                if (candidate.TryGetChargingStation(ChargingStationId, out _))
                {
                    chargingStationOperator = candidate;
                    break;
                }
            }

            if (chargingStationOperator is null)
            {
                ErrorResponse = $"The charging station '{ChargingStationId}' is unknown in the roaming network '{RoamingNetwork.Id}'!";
                return false;
            }

            var chargingPool     = chargingStationOperator.ChargingPools.First(pool => pool.ChargingStations.Contains(ChargingStationId));
            var effectivePool    = members.ChargingPools.TryGetValue(chargingStationOperator.Id, out var effectivePools) &&
                                   effectivePools.TryGetValue(chargingPool.Id, out var effective)
                                       ? effective
                                       : chargingPool;

            var operatorIndex    = RoamingNetwork.ChargingStationOperators.Ids.IndexOf(chargingStationOperator.Id);
            var poolIndex        = chargingStationOperator.ChargingPools.Ids.IndexOf(chargingPool.Id);
            var stationIndex     = effectivePool.ChargingStations.Ids.IndexOf(ChargingStationId);
            var chargingStation  = effectivePool.ChargingStations[stationIndex];

            var operatorNode     = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators].Children![operatorIndex];

            #endregion

            #region The charging pool: its skeleton, with the charging station complete

            var poolJSON = effectivePool.ToJSON(Embedded: true);

            if (!POIEffectiveTree.TryDigest(poolJSON, ChargingStationOperator.PropertyKeys.ChargingPools, HashAlgorithm, 1, ChargingStationOperator.PropertyKeys.ChargingPools, out var poolDigest, out var poolNode, out ErrorResponse))
                return false;

            if (!poolDigest.AsSpan().SequenceEqual(operatorNode.Arrays[ChargingStationOperator.PropertyKeys.ChargingPools].LeafHashes[poolIndex]))
            {
                ErrorResponse = $"The charging pool '{chargingPool.Id}' is not the one of the tree!";
                return false;
            }

            poolJSON[ChargingPool.PropertyKeys.ChargingStations] = Partial(poolNode!.Arrays[ChargingPool.PropertyKeys.ChargingStations],
                                                                           [ (stationIndex, chargingStation.ToJSON(Embedded: true)) ]);

            #endregion

            #region The operator: its skeleton, with the charging pool, the charging tariffs of the EVSEs and its parking spaces the station names

            var operatorJSON = (JObject) operatorNode.Skeleton.DeepClone();

            operatorJSON[ChargingStationOperator.PropertyKeys.ChargingPools] = Partial(operatorNode.Arrays[ChargingStationOperator.PropertyKeys.ChargingPools],
                                                                                       [ (poolIndex, poolJSON) ]);

            var effectiveTariffs = members.ChargingTariffs.TryGetValue(chargingStationOperator.Id, out var tariffs) ? tariffs : null;

            SetPartial(operatorJSON,
                       operatorNode,
                       ChargingStationOperator.PropertyKeys.ChargingTariffs,
                       chargingStation.EVSEs.SelectMany(evse => evse.ChargingTariffIds).Distinct().
                           Select(tariffId => chargingStationOperator.ChargingTariffs.Ids.IndexOf(tariffId)).
                           Where (index    => index >= 0).
                           Select(index    => (index, (effectiveTariffs is not null && effectiveTariffs.TryGetValue(chargingStationOperator.ChargingTariffs[index].Id, out var effectiveTariff)
                                                            ? effectiveTariff
                                                            : chargingStationOperator.ChargingTariffs[index]).ToJSON(Embedded: true))));

            SetPartial(operatorJSON,
                       operatorNode,
                       ChargingStationOperator.PropertyKeys.ParkingSpaces,
                       chargingStation.ParkingSpaceIds.
                           Select(parkingSpaceId => chargingStationOperator.ParkingSpaces.Ids.IndexOf(parkingSpaceId)).
                           Where (index          => index >= 0).
                           Select(index          => (index, chargingStationOperator.ParkingSpaces[index].ToJSON(Embedded: true))));

            #endregion

            #region The roaming network: its skeleton, with the operator, and what the station and its energy meters name

            var networkJSON = (JObject) Root.Skeleton.DeepClone();

            networkJSON[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators],
                                                              [ (operatorIndex, operatorJSON) ]);

            var energyMeters = chargingStation.AllEnergyMeters.ToArray();

            #region The manufacturer of the station and the ones of its energy meters, with the models they name

            if (chargingStation.ManufacturerId.HasValue)
            {

                var manufacturerIndex = RoamingNetwork.ChargingStationManufacturers.Ids.IndexOf(chargingStation.ManufacturerId.Value);

                if (manufacturerIndex >= 0)
                {

                    var manufacturer      = RoamingNetwork.ChargingStationManufacturers[manufacturerIndex];
                    var manufacturerNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationManufacturers].Children![manufacturerIndex];
                    var manufacturerJSON  = (JObject) manufacturerNode.Skeleton.DeepClone();

                    SetPartial(manufacturerJSON,
                               manufacturerNode,
                               ChargingStationManufacturer.PropertyKeys.Models,
                               chargingStation.ModelId.HasValue &&
                               manufacturer.Models.Ids.IndexOf(chargingStation.ModelId.Value) is var modelIndex && modelIndex >= 0
                                   ? [ (modelIndex, manufacturer.Models[modelIndex].ToJSON(Embedded: true)) ]
                                   : []);

                    networkJSON[POI.RoamingNetwork.PropertyKeys.ChargingStationManufacturers] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationManufacturers],
                                                                                                        [ (manufacturerIndex, manufacturerJSON) ]);

                }

            }

            var meterManufacturers = new List<(Int32, JObject)>();

            for (var manufacturerIndex = 0; manufacturerIndex < RoamingNetwork.EnergyMeterManufacturers.Count; manufacturerIndex++)
            {

                var manufacturer      = RoamingNetwork.EnergyMeterManufacturers[manufacturerIndex];
                var itsMeters         = energyMeters.Where(energyMeter => energyMeter.ManufacturerId == manufacturer.Id).ToArray();

                if (itsMeters.Length == 0)
                    continue;

                var modelIds          = itsMeters.Select(energyMeter => energyMeter.ModelId).OfType<EnergyMeterModel_Id>().ToHashSet();
                var manufacturerNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.EnergyMeterManufacturers].Children![manufacturerIndex];
                var manufacturerJSON  = (JObject) manufacturerNode.Skeleton.DeepClone();

                SetPartial(manufacturerJSON,
                           manufacturerNode,
                           EnergyMeterManufacturer.PropertyKeys.Models,
                           Enumerable.Range(0, manufacturer.Models.Count).
                                      Where (index => modelIds.Contains(manufacturer.Models[index].Id)).
                                      Select(index => (index, manufacturer.Models[index].ToJSON(Embedded: true))));

                meterManufacturers.Add((manufacturerIndex, manufacturerJSON));

            }

            if (meterManufacturers.Count > 0)
                networkJSON[POI.RoamingNetwork.PropertyKeys.EnergyMeterManufacturers] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.EnergyMeterManufacturers],
                                                                                                meterManufacturers);

            #endregion

            #region The transparency software releases it and its energy meters name, in their manufacturers

            var releaseIds     = energyMeters.SelectMany(energyMeter => energyMeter.TransparencySoftwareStatus).
                                              Concat  (chargingStation.TransparencySoftwareStatus).
                                              Select  (assignment  => assignment.TransparencySoftwareId).
                                              ToHashSet();

            var manufacturers  = new List<(Int32, JObject)>();

            for (var manufacturerIndex = 0; manufacturerIndex < RoamingNetwork.TransparencySoftwareManufacturers.Count; manufacturerIndex++)
            {

                var manufacturer      = RoamingNetwork.TransparencySoftwareManufacturers[manufacturerIndex];
                var releaseIndices    = Enumerable.Range(0, manufacturer.TransparencySoftware.Count).
                                                   Where (index => releaseIds.Contains(manufacturer.TransparencySoftware[index].Id)).
                                                   ToArray();

                if (releaseIndices.Length == 0)
                    continue;

                var manufacturerNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.TransparencySoftwareManufacturers].Children![manufacturerIndex];
                var manufacturerJSON  = (JObject) manufacturerNode.Skeleton.DeepClone();

                SetPartial(manufacturerJSON,
                           manufacturerNode,
                           TransparencySoftwareManufacturer.PropertyKeys.TransparencySoftware,
                           releaseIndices.Select(index => (index, manufacturer.TransparencySoftware[index].ToJSON(Embedded: true))));

                manufacturers.Add((manufacturerIndex, manufacturerJSON));

            }

            if (manufacturers.Count > 0)
                networkJSON[POI.RoamingNetwork.PropertyKeys.TransparencySoftwareManufacturers] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.TransparencySoftwareManufacturers],
                                                                                                         manufacturers);

            #endregion

            #region The certificates the station and its energy meters name, in the bodies issuing them

            var requestedBodies = (ConformityAssessmentBodyIds ?? []).ToHashSet();
            var certificateIds  = chargingStation.CertificateIds.
                                      Concat(energyMeters.SelectMany(energyMeter => energyMeter.CertificateIds)).
                                      ToHashSet();

            var bodies          = new List<(Int32, JObject)>();

            for (var bodyIndex = 0; bodyIndex < RoamingNetwork.ConformityAssessmentBodies.Count; bodyIndex++)
            {

                var body                = RoamingNetwork.ConformityAssessmentBodies[bodyIndex];
                var certificateIndices  = Enumerable.Range(0, body.Certificates.Count).
                                                     Where (index => certificateIds.Contains(body.Certificates[index].Id)).
                                                     ToArray();

                if (certificateIndices.Length == 0 && !requestedBodies.Contains(body.Id))
                    continue;

                var bodyNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ConformityAssessmentBodies].Children![bodyIndex];
                var bodyJSON  = (JObject) bodyNode.Skeleton.DeepClone();

                SetPartial(bodyJSON,
                           bodyNode,
                           ConformityAssessmentBody.PropertyKeys.Certificates,
                           certificateIndices.Select(index => (index, body.Certificates[index].ToJSON(Embedded: true))));

                bodies.Add((bodyIndex, bodyJSON));

            }

            if (bodies.Count > 0)
                networkJSON[POI.RoamingNetwork.PropertyKeys.ConformityAssessmentBodies] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.ConformityAssessmentBodies],
                                                                                                  bodies);

            #endregion

            #region The calibration laboratories asked for, each completely: no content names one (SPECIFICATION.md 8.4)

            var requestedLaboratories = (CalibrationLaboratoryIds ?? []).ToHashSet();
            var laboratories          = new List<(Int32, JObject)>();

            if (requestedLaboratories.Count > 0)
                for (var laboratoryIndex = 0; laboratoryIndex < RoamingNetwork.CalibrationLaboratories.Count; laboratoryIndex++)
                {

                    var laboratory = RoamingNetwork.CalibrationLaboratories[laboratoryIndex];

                    if (requestedLaboratories.Contains(laboratory.Id))
                        laboratories.Add((laboratoryIndex, laboratory.ToJSON(Embedded: true)));

                }

            if (laboratories.Count > 0)
                networkJSON[POI.RoamingNetwork.PropertyKeys.CalibrationLaboratories] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.CalibrationLaboratories],
                                                                                               laboratories);

            #endregion

            #region The grid connection point of the charging pool

            if (effectivePool.GridConnectionPointId.HasValue &&
                RoamingNetwork.TryGetGridConnectionPoint(effectivePool.GridConnectionPointId.Value, out var gridOperator, out var gridConnectionPoint))
            {

                var gridOperatorIndex  = RoamingNetwork.GridOperators.Ids.IndexOf(gridOperator.Id);
                var gridOperatorNode   = Root.Arrays[POI.RoamingNetwork.PropertyKeys.GridOperators].Children![gridOperatorIndex];
                var gridOperatorJSON   = (JObject) gridOperatorNode.Skeleton.DeepClone();

                SetPartial(gridOperatorJSON,
                           gridOperatorNode,
                           GridOperator.PropertyKeys.GridConnectionPoints,
                           [ (gridOperator.GridConnectionPoints.Ids.IndexOf(gridConnectionPoint.Id), gridOperator.EffectiveGridConnectionPoint(gridConnectionPoint).ToJSON(Embedded: true)) ]);

                networkJSON[POI.RoamingNetwork.PropertyKeys.GridOperators] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.GridOperators],
                                                       [ (gridOperatorIndex, gridOperatorJSON) ]);

            }

            #endregion

            #region The parking spaces of parking operators the station names

            var parkingOperators = new List<(Int32, JObject)>();

            for (var parkingOperatorIndex = 0; parkingOperatorIndex < RoamingNetwork.ParkingOperators.Count; parkingOperatorIndex++)
            {

                var parkingOperator  = RoamingNetwork.ParkingOperators[parkingOperatorIndex];
                var spaceIndices     = chargingStation.ParkingSpaceIds.
                                           Select(parkingSpaceId => parkingOperator.ParkingSpaces.Ids.IndexOf(parkingSpaceId)).
                                           Where (index          => index >= 0).
                                           ToArray();

                if (spaceIndices.Length == 0)
                    continue;

                var effectiveSpaces       = members.ParkingSpaces.TryGetValue(parkingOperator.Id, out var spaces) ? spaces : null;
                var parkingOperatorNode   = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ParkingOperators].Children![parkingOperatorIndex];
                var parkingOperatorJSON   = (JObject) parkingOperatorNode.Skeleton.DeepClone();

                SetPartial(parkingOperatorJSON,
                           parkingOperatorNode,
                           ParkingOperator.PropertyKeys.ParkingSpaces,
                           spaceIndices.Select(index => (index, (effectiveSpaces is not null && effectiveSpaces.TryGetValue(parkingOperator.ParkingSpaces[index].Id, out var effectiveSpace)
                                                                     ? effectiveSpace
                                                                     : parkingOperator.ParkingSpaces[index]).ToJSON(Embedded: true))));

                parkingOperators.Add((parkingOperatorIndex, parkingOperatorJSON));

            }

            if (parkingOperators.Count > 0)
                networkJSON[POI.RoamingNetwork.PropertyKeys.ParkingOperators] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.ParkingOperators], parkingOperators);

            #endregion

            #endregion

            #region It leads to the root, as it must

            if (!POIEffectiveTree.TryDigest((JObject) networkJSON.DeepClone(), POIEffectiveTree.RoamingNetworkKind, HashAlgorithm, out var digest, out ErrorResponse))
                return false;

            if (!digest.AsSpan().SequenceEqual(Root.Digest))
            {
                ErrorResponse = $"The proof of the charging station '{ChargingStationId}' does not lead to the root of the tree!";
                return false;
            }

            #endregion

            Proof          = new RoamingNetworkProof(HashAlgorithm,
                                                     networkJSON,
                                                     CommitId,
                                                     Revision,
                                                     [ .. (Attestations ?? []).Where(attestation => attestation.ETag.Equals(ETag)) ]);

            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryGetChargingStationProof(EVSEId,            out Proof, out ErrorResponse, CommitId = null, Revision = null, Attestations = null)

        /// <summary>
        /// Try to make the proof of the charging station of the given EVSE.
        /// </summary>
        /// <param name="EVSEId">The identification of an EVSE.</param>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="CommitId">The commit of the version, if known.</param>
        /// <param name="Revision">The revision of the commit, if known.</param>
        /// <param name="Attestations">The attestations of the version to embed.</param>
        public Boolean TryGetChargingStationProof(EVSE_Id                                           EVSEId,
                                                  [NotNullWhen(true)]  out RoamingNetworkProof?     Proof,
                                                  [NotNullWhen(false)] out String?                  ErrorResponse,
                                                  RoamingNetworkCommit_Id?                          CommitId                      = null,
                                                  UInt64?                                           Revision                      = null,
                                                  IEnumerable<RoamingNetworkAttestation>?           Attestations                  = null,
                                                  IEnumerable<ConformityAssessmentBody_Id>?         ConformityAssessmentBodyIds   = null,
                                                  IEnumerable<CalibrationLaboratory_Id>?            CalibrationLaboratoryIds      = null)
        {

            foreach (var chargingStationOperator in RoamingNetwork.ChargingStationOperators)
                if (chargingStationOperator.TryGetEVSE(EVSEId, out _))
                    foreach (var chargingStation in chargingStationOperator.ChargingStations)
                        if (chargingStation.EVSEs.Contains(EVSEId))
                            return TryGetChargingStationProof(chargingStation.Id, out Proof, out ErrorResponse, CommitId, Revision, Attestations, ConformityAssessmentBodyIds, CalibrationLaboratoryIds);

            Proof          = null;
            ErrorResponse  = $"The EVSE '{EVSEId}' is unknown in the roaming network '{RoamingNetwork.Id}'!";
            return false;

        }

        #endregion

        #region TryGetOfferProof(EVSEId, out Proof, out ErrorResponse, EMobilityProviderId = null, CommitId = null, Revision = null, Attestations = null)

        /// <summary>
        /// Try to make the offer proof of the given EVSE, optionally including the offers of an e-mobility provider
        /// (SPECIFICATION.md, sections 8.4 and 14.7): the roaming network pruned, giving completely its own properties with its
        /// operator and keys, the EVSE's operator and pool skeletons, the station with its EVSEs and their charging tariffs, all
        /// charging tariff offers of the operator (and of the requested provider, when in the network), the groups those offers
        /// name where they exist, complete group arrays where weak references name missing groups of present parties, and
        /// bounding provider leaves where the requested provider or a missing group's provider prefix is not in the network.
        /// </summary>
        /// <param name="EVSEId">The identification of an EVSE.</param>
        /// <param name="Proof">The offer proof.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="EMobilityProviderId">An optional e-mobility provider whose offers at the EVSE are proved as well.</param>
        /// <param name="CommitId">The commit of the version, if known.</param>
        /// <param name="Revision">The revision of the commit, if known.</param>
        /// <param name="Attestations">The attestations of the version to embed.</param>
        public Boolean TryGetOfferProof(EVSE_Id                                           EVSEId,
                                        [NotNullWhen(true)]  out RoamingNetworkProof?     Proof,
                                        [NotNullWhen(false)] out String?                  ErrorResponse,
                                        EMobilityProvider_Id?                             EMobilityProviderId   = null,
                                        RoamingNetworkCommit_Id?                          CommitId              = null,
                                        UInt64?                                           Revision              = null,
                                        IEnumerable<RoamingNetworkAttestation>?           Attestations          = null)
        {

            Proof = null;

            #region The EVSE, its charging station, charging pool and operator

            if (!RoamingNetwork.TryGetChargingStationOperatorById(EVSEId.OperatorId, out var chargingStationOperator) ||
                !chargingStationOperator.TryGetEVSE(EVSEId, out _))
            {
                ErrorResponse = $"The EVSE '{EVSEId}' is unknown in the roaming network '{RoamingNetwork.Id}'!";
                return false;
            }

            var chargingPool   = chargingStationOperator.ChargingPools.First(pool => pool.ChargingStations.Any(station => station.EVSEs.Contains(EVSEId)));
            var effectivePool  = members.ChargingPools.TryGetValue(chargingStationOperator.Id, out var effectivePools) &&
                                 effectivePools.TryGetValue(chargingPool.Id, out var effective)
                                     ? effective
                                     : chargingPool;

            var operatorIndex    = RoamingNetwork.ChargingStationOperators.Ids.IndexOf(chargingStationOperator.Id);
            var poolIndex        = chargingStationOperator.ChargingPools.Ids.IndexOf(chargingPool.Id);
            var stationIndex     = effectivePool.ChargingStations.Select((station, index) => (station, index)).First(item => item.station.EVSEs.Contains(EVSEId)).index;
            var chargingStation  = effectivePool.ChargingStations[stationIndex];
            var operatorNode     = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators].Children![operatorIndex];

            #endregion

            #region The charging pool and charging station

            var poolJSON = effectivePool.ToJSON(Embedded: true);

            if (!POIEffectiveTree.TryDigest(poolJSON, ChargingStationOperator.PropertyKeys.ChargingPools, HashAlgorithm, 1, ChargingStationOperator.PropertyKeys.ChargingPools, out var poolDigest, out var poolNode, out ErrorResponse))
                return false;

            if (!poolDigest.AsSpan().SequenceEqual(operatorNode.Arrays[ChargingStationOperator.PropertyKeys.ChargingPools].LeafHashes[poolIndex]))
            {
                ErrorResponse = $"The charging pool '{chargingPool.Id}' is not the one of the tree!";
                return false;
            }

            poolJSON[ChargingPool.PropertyKeys.ChargingStations] = Partial(poolNode!.Arrays[ChargingPool.PropertyKeys.ChargingStations],
                                                                           [ (stationIndex, chargingStation.ToJSON(Embedded: true)) ]);

            #endregion

            #region The operator: its skeleton, pool, regular tariffs and complete chargingTariffOffers

            var operatorJSON = (JObject) operatorNode.Skeleton.DeepClone();

            operatorJSON[ChargingStationOperator.PropertyKeys.ChargingPools] = Partial(operatorNode.Arrays[ChargingStationOperator.PropertyKeys.ChargingPools],
                                                                                       [ (poolIndex, poolJSON) ]);

            var effectiveTariffs = members.ChargingTariffs.TryGetValue(chargingStationOperator.Id, out var tariffs) ? tariffs : null;

            SetPartial(operatorJSON,
                       operatorNode,
                       ChargingStationOperator.PropertyKeys.ChargingTariffs,
                       chargingStation.EVSEs.SelectMany(evse => evse.ChargingTariffIds).Distinct().
                           Select(tariffId => chargingStationOperator.ChargingTariffs.Ids.IndexOf(tariffId)).
                           Where (index    => index >= 0).
                           Select(index    => (index, (effectiveTariffs is not null && effectiveTariffs.TryGetValue(chargingStationOperator.ChargingTariffs[index].Id, out var effectiveTariff)
                                                            ? effectiveTariff
                                                            : chargingStationOperator.ChargingTariffs[index]).ToJSON(Embedded: true))));

            if (chargingStationOperator.ChargingTariffOffers.Count > 0)
                operatorJSON[ChargingStationOperator.PropertyKeys.ChargingTariffOffers] = new JArray(chargingStationOperator.ChargingTariffOffers.Select(offer => offer.ToJSON(Embedded: true)));

            #endregion

            #region Groups named by the operator's and requested provider's offers, and provider absence bounds

            var requestedProvider        = EMobilityProviderId.HasValue && RoamingNetwork.TryGetEMobilityProviderById(EMobilityProviderId.Value, out var foundProvider)
                                               ? foundProvider
                                               : null;

            var csoGroupLeaves           = new Dictionary<ChargingStationOperator_Id, Dictionary<String, List<(Int32 Index, JObject Entity)>>>();
            var empGroupLeaves           = new Dictionary<EMobilityProvider_Id,       Dictionary<String, List<(Int32 Index, JObject Entity)>>>();
            var operatorCompleteGroups   = new HashSet<String>(StringComparer.Ordinal);
            var empCompleteGroups        = new Dictionary<EMobilityProvider_Id,       HashSet<String>>();
            var absentProviderPrefixes   = new HashSet<ChargingStationOperator_Id>();

            void AddGroupLeaf<TPartyId>(Dictionary<TPartyId, Dictionary<String, List<(Int32 Index, JObject Entity)>>>  Target,
                                        TPartyId                                                                        PartyId,
                                        String                                                                          ChildArray,
                                        Int32                                                                           Index,
                                        JObject                                                                         Entity)
                where TPartyId : notnull
            {
                if (!Target.TryGetValue(PartyId, out var byKind))
                    Target[PartyId] = byKind = new Dictionary<String, List<(Int32, JObject)>>(StringComparer.Ordinal);
                if (!byKind.TryGetValue(ChildArray, out var list))
                    byKind[ChildArray] = list = [];
                list.Add((Index, Entity));
            }

            void ResolveGroup<TGroupId, TGroup>(TGroupId                                                        GroupId,
                                                ChargingStationOperator_Id                                      Prefix,
                                                String                                                          ChildArray,
                                                Func<ChargingStationOperator, POICollection<TGroupId, TGroup>>  CSOCollection,
                                                Func<EMobilityProvider,       POICollection<TGroupId, TGroup>>  EMPCollection,
                                                Func<TGroup, JObject>                                           ToJSON)
                where TGroupId : notnull
                where TGroup   : class
            {

                if (RoamingNetwork.TryGetChargingStationOperatorById(Prefix, out var groupCSO))
                {
                    var csoGroups = CSOCollection(groupCSO);
                    var index     = csoGroups.Ids.IndexOf(GroupId);
                    if (index >= 0)
                    {
                        AddGroupLeaf(csoGroupLeaves, groupCSO.Id, ChildArray, index, ToJSON(csoGroups[index]));
                        return;
                    }
                }

                if (EMobilityProvider_Id.TryParse(Prefix.ToString(), out var empId) &&
                    RoamingNetwork.TryGetEMobilityProviderById(empId, out var groupEMP))
                {
                    var empGroups = EMPCollection(groupEMP);
                    var index     = empGroups.Ids.IndexOf(GroupId);
                    if (index >= 0)
                    {
                        AddGroupLeaf(empGroupLeaves, groupEMP.Id, ChildArray, index, ToJSON(empGroups[index]));
                        return;
                    }
                }

                // Dangling weak reference: prove absence on the EVSE's operator (if same prefix) and on any provider of this prefix.
                if (Prefix == chargingStationOperator.Id)
                    operatorCompleteGroups.Add(ChildArray);

                if (EMobilityProvider_Id.TryParse(Prefix.ToString(), out var missingEmpId) &&
                    RoamingNetwork.TryGetEMobilityProviderById(missingEmpId, out var existingEMP))
                {
                    if (!empCompleteGroups.TryGetValue(existingEMP.Id, out var kinds))
                        empCompleteGroups[existingEMP.Id] = kinds = new HashSet<String>(StringComparer.Ordinal);
                    kinds.Add(ChildArray);
                }
                else
                {
                    absentProviderPrefixes.Add(Prefix);
                }

            }

            foreach (var offer in chargingStationOperator.ChargingTariffOffers.Concat(requestedProvider is not null ? (IEnumerable<ChargingTariffOffer>) requestedProvider.ChargingTariffOffers : []))
            {

                foreach (var groupId in offer.EVSEGroupIds)
                    ResolveGroup(groupId, groupId.OperatorId, ChargingStationOperator.PropertyKeys.EVSEGroups,
                                 cso => cso.EVSEGroups, emp => emp.EVSEGroups, group => group.ToJSON(Embedded: true));

                foreach (var groupId in offer.ChargingStationGroupIds)
                    ResolveGroup(groupId, groupId.OperatorId, ChargingStationOperator.PropertyKeys.ChargingStationGroups,
                                 cso => cso.ChargingStationGroups, emp => emp.ChargingStationGroups, group => group.ToJSON(Embedded: true));

                foreach (var groupId in offer.ChargingPoolGroupIds)
                    ResolveGroup(groupId, groupId.OperatorId, ChargingStationOperator.PropertyKeys.ChargingPoolGroups,
                                 cso => cso.ChargingPoolGroups, emp => emp.ChargingPoolGroups, group => group.ToJSON(Embedded: true));

            }

            if (EMobilityProviderId.HasValue && requestedProvider is null)
                absentProviderPrefixes.Add(ChargingStationOperator_Id.Parse($"{EMobilityProviderId.Value.CountryCode.Alpha2Code.ToUpperInvariant()}*{EMobilityProviderId.Value.Suffix.ToUpperInvariant()}"));

            void ApplyGroupArrays(JObject                                                          PartyJSON,
                                  POITreeNode                                                      PartyNode,
                                  HashSet<String>?                                                 CompleteKinds,
                                  Dictionary<String, List<(Int32 Index, JObject Entity)>>?         PartialLeaves,
                                  (String ChildArray, Func<IEnumerable<JObject>> AllEntities)[]    GroupKinds)
            {
                foreach (var (childArray, allEntities) in GroupKinds)
                {
                    if (CompleteKinds?.Contains(childArray) == true)
                    {
                        var all = allEntities().ToArray();
                        if (all.Length > 0)
                            PartyJSON[childArray] = new JArray(all);
                    }
                    else if (PartialLeaves is not null && PartialLeaves.TryGetValue(childArray, out var leaves))
                    {
                        SetPartial(PartyJSON, PartyNode, childArray, leaves);
                    }
                }
            }

            ApplyGroupArrays(operatorJSON,
                             operatorNode,
                             operatorCompleteGroups,
                             csoGroupLeaves.GetValueOrDefault(chargingStationOperator.Id),
                             [ (ChargingStationOperator.PropertyKeys.EVSEGroups,             () => chargingStationOperator.EVSEGroups.           Select(g => g.ToJSON(Embedded: true))),
                               (ChargingStationOperator.PropertyKeys.ChargingStationGroups,  () => chargingStationOperator.ChargingStationGroups.Select(g => g.ToJSON(Embedded: true))),
                               (ChargingStationOperator.PropertyKeys.ChargingPoolGroups,     () => chargingStationOperator.ChargingPoolGroups.   Select(g => g.ToJSON(Embedded: true))) ]);

            var operatorLeaves = new List<(Int32 Index, JObject Entity)> { (operatorIndex, operatorJSON) };

            foreach (var (otherCSOId, partialGroups) in csoGroupLeaves)
            {
                if (otherCSOId == chargingStationOperator.Id)
                    continue;

                var otherIndex = RoamingNetwork.ChargingStationOperators.Ids.IndexOf(otherCSOId);
                var otherNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators].Children![otherIndex];
                var otherJSON  = (JObject) otherNode.Skeleton.DeepClone();

                foreach (var (childArray, leaves) in partialGroups)
                    SetPartial(otherJSON, otherNode, childArray, leaves);

                operatorLeaves.Add((otherIndex, otherJSON));
            }

            var networkJSON = (JObject) Root.Skeleton.DeepClone();

            networkJSON[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.ChargingStationOperators],
                                                                                            operatorLeaves);

            var includedProviderIndices = new HashSet<Int32>();

            if (requestedProvider is not null)
                includedProviderIndices.Add(RoamingNetwork.EMobilityProviders.Ids.IndexOf(requestedProvider.Id));

            foreach (var empId in empGroupLeaves.Keys.Concat(empCompleteGroups.Keys))
                includedProviderIndices.Add(RoamingNetwork.EMobilityProviders.Ids.IndexOf(empId));

            if (absentProviderPrefixes.Count > 0 && RoamingNetwork.EMobilityProviders.Count > 0)
            {

                var providerIdTexts = RoamingNetwork.EMobilityProviders.Select(provider => provider.Id.ToString()).ToArray();

                foreach (var prefix in absentProviderPrefixes)
                {

                    var text = prefix.ToString();
                    var cc   = text[..2];
                    var ppp  = text[3..];

                    foreach (var spelling in new[] { $"{cc}*{ppp}", $"{cc}-{ppp}", $"{cc}{ppp}" })
                    {

                        var pos = 0;
                        while (pos < providerIdTexts.Length && String.CompareOrdinal(providerIdTexts[pos], spelling) < 0)
                            pos++;

                        if (pos == 0)
                            includedProviderIndices.Add(0);
                        else if (pos == providerIdTexts.Length)
                            includedProviderIndices.Add(providerIdTexts.Length - 1);
                        else
                        {
                            includedProviderIndices.Add(pos - 1);
                            includedProviderIndices.Add(pos);
                        }

                    }

                }

            }

            if (includedProviderIndices.Count > 0)
            {

                var providerLeaves = new List<(Int32 Index, JObject Entity)>();

                foreach (var providerIndex in includedProviderIndices.Order())
                {

                    var provider      = RoamingNetwork.EMobilityProviders[providerIndex];
                    var providerNode  = Root.Arrays[POI.RoamingNetwork.PropertyKeys.EMobilityProviders].Children![providerIndex];
                    var providerJSON  = (JObject) providerNode.Skeleton.DeepClone();

                    if (requestedProvider is not null && provider.Id == requestedProvider.Id && provider.ChargingTariffOffers.Count > 0)
                        providerJSON[EMobilityProvider.PropertyKeys.ChargingTariffOffers] = new JArray(provider.ChargingTariffOffers.Select(offer => offer.ToJSON(Embedded: true)));

                    ApplyGroupArrays(providerJSON,
                                     providerNode,
                                     empCompleteGroups.GetValueOrDefault(provider.Id),
                                     empGroupLeaves.   GetValueOrDefault(provider.Id),
                                     [ (EMobilityProvider.PropertyKeys.EVSEGroups,             () => provider.EVSEGroups.           Select(g => g.ToJSON(Embedded: true))),
                                       (EMobilityProvider.PropertyKeys.ChargingStationGroups,  () => provider.ChargingStationGroups.Select(g => g.ToJSON(Embedded: true))),
                                       (EMobilityProvider.PropertyKeys.ChargingPoolGroups,     () => provider.ChargingPoolGroups.   Select(g => g.ToJSON(Embedded: true))) ]);

                    providerLeaves.Add((providerIndex, providerJSON));

                }

                networkJSON[POI.RoamingNetwork.PropertyKeys.EMobilityProviders] = Partial(Root.Arrays[POI.RoamingNetwork.PropertyKeys.EMobilityProviders],
                                                                                          providerLeaves);

            }

            #endregion

            #region It leads to the root, as it must

            if (!POIEffectiveTree.TryDigest((JObject) networkJSON.DeepClone(), POIEffectiveTree.RoamingNetworkKind, HashAlgorithm, out var digest, out ErrorResponse))
                return false;

            if (!digest.AsSpan().SequenceEqual(Root.Digest))
            {
                ErrorResponse = $"The offer proof of the EVSE '{EVSEId}' does not lead to the root of the tree!";
                return false;
            }

            #endregion

            Proof          = new RoamingNetworkProof(HashAlgorithm,
                                                     networkJSON,
                                                     CommitId,
                                                     Revision,
                                                     [ .. (Attestations ?? []).Where(attestation => attestation.ETag.Equals(ETag)) ]);

            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region (private) Partial(Array, Leaves)

        /// <summary>
        /// The given child array in its partial form: the given children, at their indices, with their audit paths.
        /// </summary>
        private JObject Partial(POITreeArray                         Array,
                                IEnumerable<(Int32 Index, JObject Entity)>  Leaves)

            => new (
                   new JProperty(POIEffectiveTree.SizeProperty,    (UInt64) Array.LeafHashes.Count),
                   new JProperty(POIEffectiveTree.LeavesProperty,  new JArray(
                       Leaves.OrderBy(leaf => leaf.Index).
                              Select (leaf => new JObject(
                                                  new JProperty(POIEffectiveTree.IndexProperty,      leaf.Index),
                                                  new JProperty(POIEffectiveTree.AuditPathProperty,  new JArray(POIMerkleTree.AuditPathOfLeafHashes(HashAlgorithm, Array.LeafHashes, leaf.Index).
                                                                                                                                 Select(hash => Convert.ToHexStringLower(hash)))),
                                                  new JProperty(POIEffectiveTree.EntityProperty,     leaf.Entity)
                                              ))
                   ))
               );

        #endregion

        #region (private) SetPartial(JSON, Node, ChildArray, Leaves)

        /// <summary>
        /// Give the given children of the given child array of an entity, where there are any; it stays pruned otherwise.
        /// </summary>
        private void SetPartial(JObject                                     JSON,
                                POITreeNode                                 Node,
                                String                                      ChildArray,
                                IEnumerable<(Int32 Index, JObject Entity)>  Leaves)
        {

            var leaves = Leaves.DistinctBy(leaf => leaf.Index).ToArray();

            if (leaves.Length > 0 && Node.Arrays.TryGetValue(ChildArray, out var array))
                JSON[ChildArray] = Partial(array, leaves);

        }

        #endregion

    }

}

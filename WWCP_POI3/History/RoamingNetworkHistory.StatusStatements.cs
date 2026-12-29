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

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What became of an operational status statement given to a history.
    /// </summary>
    public enum POIStatusStatementResult
    {

        /// <summary>
        /// It was taken: the current statement of its entity now.
        /// </summary>
        Taken,

        /// <summary>
        /// It was taken before.
        /// </summary>
        Known,

        /// <summary>
        /// Its entity has a later statement already.
        /// </summary>
        Outdated,

        /// <summary>
        /// It was refused: invalid, of an unknown entity or key, or not following the statement before.
        /// </summary>
        Refused

    }


    /// <summary>
    /// The optional CPO-signed operational status statements of a history (SPECIFICATION.md, section 12.6): analogous to
    /// price statements, kept per entity chain and optionally committed to checkpoints for AFIR/SLA availability audits and
    /// reservation dispute resolution. When <see cref="StatusStatementSigners"/> is empty (the default), unsigned live
    /// WebSocket runtime status updates incur zero signing or storage overhead.
    /// </summary>
    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        /// <summary>
        /// The most status statements of one charging station operator a history keeps for its next checkpoint by default.
        /// </summary>
        public const Int32  DefaultMaxPendingStatusStatementsPerOperator  = 100_000;

        /// <summary>
        /// The highest sequence of a status statement a history takes or makes: 2^53 - 1.
        /// </summary>
        public const UInt64 MaxStatusStatementSequence                    = RoamingNetworkStatusStatement.MaxSequence;

        /// <summary>
        /// How far beyond the current statement of its entity the sequence of a status statement taken may lie.
        /// </summary>
        public const UInt64 MaxStatusStatementSequenceGap                 = 1_000_000;

        private readonly Lock                                                                                   statusStatementLock           = new ();
        private readonly Dictionary<(String EntityType, String EntityId), RoamingNetworkStatusStatement>        statusStatements              = new (ChainComparer);
        private readonly List<RoamingNetworkStatusStatement>                                                    pendingStatusStatements       = [];
        private readonly Dictionary<ChargingStationOperator_Id, Int32>                                          pendingStatusPerOperator      = [];
        private readonly Dictionary<RoamingNetworkCheckpoint_Id, ImmutableArray<RoamingNetworkStatusStatement>> checkpointStatusStatements    = [];
        private readonly Dictionary<(String EntityType, String EntityId), RoamingNetworkStatusStatement>        previousEpochStatusStatements = new (ChainComparer);
        private          RoamingNetworkCheckpoint?                                                              latestCheckpointForStatus;
        private readonly AsyncLocal<Boolean>                                                                    applyingStatusStatement       = new ();

        #endregion

        #region Properties

        /// <summary>
        /// Optional keys that automatically sign an operational status statement whenever the operational or administrative
        /// status of a charging pool, charging station or EVSE of their charging station operators changes. Empty by default
        /// so unsigned runtime status updates stay zero-overhead.
        /// </summary>
        public ImmutableArray<RoamingNetworkCommitSigner>   StatusStatementSigners                 { get; set; } = [];

        /// <summary>
        /// How long a status statement made here is valid, unless until the next one of its entity: null by default.
        /// </summary>
        public TimeSpan?                                    StatusStatementValidity                { get; set; }

        /// <summary>
        /// How long before its end RefreshStatusStatements(…) states the operational status of an entity anew: 5 minutes by default.
        /// </summary>
        public TimeSpan                                     StatusStatementRenewal                 { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The most status statements of one charging station operator this history keeps for its next checkpoint.
        /// </summary>
        public Int32                                        MaxPendingStatusStatementsPerOperator  { get; set; } = DefaultMaxPendingStatusStatementsPerOperator;

        /// <summary>
        /// The current status statement of every entity, by their entity types and identifications in ordinal order.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement> StatusStatements
        {
            get
            {
                lock (statusStatementLock)
                {
                    return RoamingNetworkStatusStatement.InOrder(statusStatements.Values);
                }
            }
        }

        /// <summary>
        /// The status statements taken since the latest checkpoint, which the next checkpoint made here names, in the order
        /// they were taken.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement> PendingStatusStatements
        {
            get
            {
                lock (statusStatementLock)
                {
                    return [ .. pendingStatusStatements ];
                }
            }
        }

        #endregion

        #region Events

        /// <summary>
        /// Called for every operational status statement this history takes, made here or taken from another server.
        /// </summary>
        public event OnRoamingNetworkStatusStatementDelegate?  OnStatusStatement;

        #endregion


        #region (private static) ChainOf(StatusStatement)

        private static (String EntityType, String EntityId) ChainOf(RoamingNetworkStatusStatement StatusStatement)
            => ChainOf(StatusStatement.EntityType, StatusStatement.EntityId);

        #endregion

        #region TryGetStatusStatement(EntityType, EntityId, out StatusStatement)

        /// <summary>
        /// Try to return the current operational status statement of the given charging pool, charging station or EVSE.
        /// </summary>
        public Boolean TryGetStatusStatement(String                                                   EntityType,
                                             String                                                   EntityId,
                                             [NotNullWhen(true)] out RoamingNetworkStatusStatement?   StatusStatement)
        {
            lock (statusStatementLock)
            {
                return statusStatements.TryGetValue(ChainOf(EntityType, EntityId), out StatusStatement);
            }
        }

        #endregion

        #region StatusStatementsOf(ChargingStationId) / StatusStatementsOf(EVSEId)

        /// <summary>
        /// The current status statements of the given charging station of the head: of its charging pool, of itself and of its EVSEs.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement> StatusStatementsOf(ChargingStation_Id ChargingStationId)
        {

            var network = Head.RoamingNetwork;

            if (!network.TryGetChargingStationOperatorById(ChargingStationId.OperatorId, out var chargingStationOperator) ||
                !chargingStationOperator.TryGetChargingStation(ChargingStationId, out var chargingStation))
            {
                return [];
            }

            var chargingPool = chargingStationOperator.ChargingPools.FirstOrDefault(pool => pool.ChargingStations.Contains(ChargingStationId));
            var entities     = new List<(String, String)>();

            if (chargingPool is not null)
                entities.Add((nameof(ChargingPool), chargingPool.Id.ToString()));

            entities.Add((nameof(ChargingStation), ChargingStationId.ToString()));
            entities.AddRange(chargingStation.EVSEs.Select(evse => (nameof(EVSE), evse.Id.ToString())));

            return StatusStatementsOf(entities);

        }

        /// <summary>
        /// The current status statements of the given EVSE of the head: of its charging pool, of its charging station and of itself.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement> StatusStatementsOf(EVSE_Id EVSEId)
        {

            var network = Head.RoamingNetwork;

            if (!network.TryGetChargingStationOperatorById(EVSEId.OperatorId, out var chargingStationOperator))
                return [];

            var chargingStation = chargingStationOperator.ChargingPools.SelectMany(pool => pool.ChargingStations).FirstOrDefault(station => station.EVSEs.Contains(EVSEId));

            if (chargingStation is null)
                return [];

            var chargingPool = chargingStationOperator.ChargingPools.FirstOrDefault(pool => pool.ChargingStations.Contains(chargingStation.Id));
            var entities     = new List<(String, String)>();

            if (chargingPool is not null)
                entities.Add((nameof(ChargingPool), chargingPool.Id.ToString()));

            entities.Add((nameof(ChargingStation), chargingStation.Id.ToString()));
            entities.Add((nameof(EVSE),            EVSEId.ToString()));

            return StatusStatementsOf(entities);

        }

        #endregion

        #region TryAddStatusStatement(StatusStatement, out ErrorResponse, At = null)

        /// <summary>
        /// Take an operational status statement of another server after checking it against the head (SPECIFICATION.md,
        /// section 12.6). Taken, it updates the runtime status (and adminStatus when present) of the entity as of its validFrom.
        /// </summary>
        public POIStatusStatementResult TryAddStatusStatement(RoamingNetworkStatusStatement  StatusStatement,
                                                              out String?                    ErrorResponse,
                                                              DateTimeOffset?                At   = null)
        {

            if (StatusStatement is null)
            {
                ErrorResponse = "The given status statement must not be null!";
                return POIStatusStatementResult.Refused;
            }

            if (!CheckStatusStatement(StatusStatement, Head.RoamingNetwork, At ?? Timestamp.Now, out ErrorResponse))
                return POIStatusStatementResult.Refused;

            POIStatusStatementResult result;

            lock (statusStatementLock)
            {
                result = TakeStatusStatement(StatusStatement, out ErrorResponse);
            }

            if (result == POIStatusStatementResult.Taken)
            {
                var wasApplying = applyingStatusStatement.Value;
                applyingStatusStatement.Value = true;
                try
                {
                    if (StatusStatement.AdminStatus is not null)
                        RuntimeStatus.TryUpdate(POIRuntimeStatusKind.AdminStatus,
                                                StatusStatement.EntityType,
                                                StatusStatement.EntityId,
                                                StatusStatement.AdminStatus,
                                                StatusStatement.ValidFrom,
                                                out _,
                                                out _);

                    RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status,
                                            StatusStatement.EntityType,
                                            StatusStatement.EntityId,
                                            StatusStatement.Status,
                                            StatusStatement.ValidFrom,
                                            out _,
                                            out _);
                }
                finally
                {
                    applyingStatusStatement.Value = wasApplying;
                }
            }

            return result;

        }

        #endregion

        #region TryStateStatus(EntityType, EntityId, out StatusStatement, out ErrorResponse, Status = null, AdminStatus = null, Reservation = null, At = null, ValidFrom = null, ValidUntil = null)

        /// <summary>
        /// Sign and take a new operational status statement of the given charging pool, charging station or EVSE with the
        /// <see cref="StatusStatementSigners"/> key of its charging station operator. When <paramref name="Status"/> is
        /// omitted, the entity's current runtime status is stated.
        /// </summary>
        public Boolean TryStateStatus(String                                                   EntityType,
                                      String                                                   EntityId,
                                      [NotNullWhen(true)]  out RoamingNetworkStatusStatement?  StatusStatement,
                                      [NotNullWhen(false)] out String?                         ErrorResponse,
                                      String?                                                  Status        = null,
                                      String?                                                  AdminStatus   = null,
                                      POIStatusReservation?                                    Reservation   = null,
                                      DateTimeOffset?                                          At            = null,
                                      DateTimeOffset?                                          ValidFrom     = null,
                                      DateTimeOffset?                                          ValidUntil    = null)
        {

            StatusStatement = null;

            if (RoamingNetworkStatusStatement.OperatorOf(EntityType, EntityId) is not ChargingStationOperator_Id operatorId)
            {
                ErrorResponse = $"Invalid identification of {POIJSON.WithArticle(EntityType, false)}: only charging pools, charging stations and EVSEs have operational status statements!";
                return false;
            }

            if (StatusStatementSignerOf(operatorId) is not RoamingNetworkCommitSigner signer)
            {
                ErrorResponse = $"This history has no status statement signer of the charging station operator '{operatorId}'!";
                return false;
            }

            var currentRuntime = CurrentOperationalStatusOf(EntityType, EntityId);
            var effectiveStatus = Status ?? currentRuntime?.Status;
            var effectiveAdmin  = AdminStatus ?? currentRuntime?.AdminStatus;

            if (effectiveStatus is null)
            {
                ErrorResponse = $"The {EntityType} '{EntityId}' has no operational status!";
                return false;
            }

            var signedAt = At ?? Timestamp.Now;

            if (!TryStateStatusAnew(signer,
                                    EntityType,
                                    EntityId,
                                    effectiveStatus,
                                    effectiveAdmin,
                                    Reservation,
                                    signedAt,
                                    ValidFrom ?? signedAt,
                                    ValidUntil,
                                    OnlyWhenChanged: false,
                                    out StatusStatement,
                                    out ErrorResponse))
            {
                return false;
            }

            if (Status is not null || AdminStatus is not null)
            {
                var wasApplying = applyingStatusStatement.Value;
                applyingStatusStatement.Value = true;
                try
                {
                    if (effectiveAdmin is not null)
                        RuntimeStatus.TryUpdate(POIRuntimeStatusKind.AdminStatus,
                                                EntityType,
                                                EntityId,
                                                effectiveAdmin,
                                                StatusStatement.ValidFrom,
                                                out _,
                                                out _);

                    RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status,
                                            EntityType,
                                            EntityId,
                                            effectiveStatus,
                                            StatusStatement.ValidFrom,
                                            out _,
                                            out _);
                }
                finally
                {
                    applyingStatusStatement.Value = wasApplying;
                }
            }

            return true;

        }

        #endregion

        #region RefreshStatusStatements(At = null)

        /// <summary>
        /// State the operational status of every entity anew whose current status statement was made here and ends within
        /// <see cref="StatusStatementRenewal"/>.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement> RefreshStatusStatements(DateTimeOffset? At = null)
        {

            var at      = At ?? Timestamp.Now;
            var signers = StatusStatementSigners;

            if (signers.IsDefaultOrEmpty || !StatusStatementValidity.HasValue)
                return [];

            RoamingNetworkStatusStatement[] ending;

            lock (statusStatementLock)
            {
                ending = [ .. statusStatements.Values.Where(statement => statement.ValidUntil.HasValue &&
                                                                         statement.ValidUntil.Value - at < StatusStatementRenewal &&
                                                                         signers.Any(signer => signer.Signer == statement.Signer.ToString() &&
                                                                                               signer.KeyId  == statement.KeyId)) ];
            }

            var made = new List<RoamingNetworkStatusStatement>();

            foreach (var statement in ending)
                if (StatusStatementSignerOf(statement.Signer) is RoamingNetworkCommitSigner signer &&
                    CurrentOperationalStatusOf(statement.EntityType, statement.EntityId) is var (status, adminStatus) &&
                    TryStateStatusAnew(signer,
                                       statement.EntityType,
                                       statement.EntityId,
                                       status,
                                       adminStatus,
                                       status == "reserved" ? statement.Reservation : null,
                                       at,
                                       at,
                                       null,
                                       OnlyWhenChanged: false,
                                       out var newStatement,
                                       out _))
                {
                    made.Add(newStatement);
                }

            return made;

        }

        #endregion


        #region StatusStatementsOf(CheckpointId) / TryGetStatusStatementProof / TryAddCheckpointStatusStatements

        /// <summary>
        /// The operational status statements the given checkpoint names, in the order of its tree, when this history holds them.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement>? StatusStatementsOf(RoamingNetworkCheckpoint_Id CheckpointId)
        {
            lock (statusStatementLock)
            {
                if (checkpointStatusStatements.TryGetValue(CheckpointId, out var ordered))
                    return ordered;
            }

            return TryGetArchivedCheckpointStatusStatements(CheckpointId, out var archived)
                       ? archived
                       : null;
        }

        /// <summary>
        /// Try to make the proof that the status statement of the given digest is one the given checkpoint names.
        /// </summary>
        public Boolean TryGetStatusStatementProof(RoamingNetworkCheckpoint_Id                                   CheckpointId,
                                                  String                                                        Digest,
                                                  [NotNullWhen(true)]  out RoamingNetworkStatusStatementProof?  Proof,
                                                  [NotNullWhen(false)] out String?                              ErrorResponse)
        {

            Proof = null;

            if (!TryGetCheckpoint(CheckpointId, out var checkpoint))
            {
                ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here!";
                return false;
            }

            if (StatusStatementsOf(CheckpointId) is not IReadOnlyList<RoamingNetworkStatusStatement> ordered)
            {
                ErrorResponse = checkpoint.StatusStatementsSize == 0
                                    ? $"The checkpoint '{CheckpointId}' names no status statements!"
                                    : $"The status statements of the checkpoint '{CheckpointId}' are not held here!";
                return false;
            }

            var index = -1;

            for (var position = 0; position < ordered.Count; position++)
                if (ordered[position].Digest == Digest)
                {
                    index = position;
                    break;
                }

            if (index < 0)
            {
                ErrorResponse = $"The checkpoint '{CheckpointId}' names no status statement '{Digest}'!";
                return false;
            }

            Proof = new RoamingNetworkStatusStatementProof(CheckpointId,
                                                           ordered[index],
                                                           (UInt64) index,
                                                           (UInt64) ordered.Count,
                                                           POIMerkleTree.AuditPathOfLeafHashes(checkpoint.IdentificationHash,
                                                                                               [ .. ordered.Select(statement => POIMerkleTree.LeafHash(checkpoint.IdentificationHash, statement.Leaf)) ],
                                                                                               index));

            ErrorResponse = null;
            return true;

        }

        /// <summary>
        /// Take the operational status statements a checkpoint of this history names after checking them (SPECIFICATION.md,
        /// section 12.6). A witness signs a checkpoint naming status statements only after checking them.
        /// </summary>
        public Boolean TryAddCheckpointStatusStatements(RoamingNetworkCheckpoint_Id                 CheckpointId,
                                                        IEnumerable<RoamingNetworkStatusStatement>  StatusStatements,
                                                        [NotNullWhen(false)] out String?            ErrorResponse)
        {

            lock (historyLock)
            {

                if (!checkpointIndex.TryGetValue(CheckpointId, out var index))
                {
                    ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here!";
                    return false;
                }

                var checkpoint = checkpoints[index];

                if (!CheckCheckpointStatusStatements(checkpoint, StatusStatements, out var ordered, out ErrorResponse))
                    return false;

                lock (statusStatementLock)
                {

                    if (checkpointStatusStatements.ContainsKey(CheckpointId))
                        return true;

                    StoreAppend(RoamingNetworkHistoryLogEntry.ForCheckpointStatusStatements(CheckpointId, ordered));

                    TakeCheckpointStatusStatements(CheckpointId, ordered);

                }

                return true;

            }

        }

        #endregion


        #region (private) CheckStatusStatement / TakeStatusStatement / TakeStoredStatusStatement / TryStateStatusAnew / OperationalStatusChanged

        private Boolean CheckStatusStatement(RoamingNetworkStatusStatement     StatusStatement,
                                             RoamingNetwork                    RoamingNetwork,
                                             DateTimeOffset                    At,
                                             [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (StatusStatement.RoamingNetworkId != RoamingNetworkId)
            {
                ErrorResponse = $"The status statement is one of the roaming network '{StatusStatement.RoamingNetworkId}', not of '{RoamingNetworkId}'!";
                return false;
            }

            if (SignatureAlgorithmError(StatusStatement.Algorithm, "the status statement") is String algorithmError)
            {
                ErrorResponse = algorithmError;
                return false;
            }

            if (StatusStatement.ValidUntil.HasValue && At > StatusStatement.ValidUntil.Value)
            {
                ErrorResponse = $"The status statement is no longer valid: it ended at {StatusStatement.ValidUntil.Value.ToISO8601()}!";
                return false;
            }

            return TryGetOperatorOf(StatusStatement, RoamingNetwork, out var chargingStationOperator, out ErrorResponse) &&
                   StatusStatement.TryVerify(chargingStationOperator.SigningKeys, out ErrorResponse);

        }

        /// <summary>
        /// The charging station operator of the given status statement in the given version, when it has the entity, spelled
        /// as there.
        /// </summary>
        private static Boolean TryGetOperatorOf(RoamingNetworkStatusStatement                      StatusStatement,
                                                RoamingNetwork                                     RoamingNetwork,
                                                [NotNullWhen(true)]  out ChargingStationOperator?  ChargingStationOperator,
                                                [NotNullWhen(false)] out String?                   ErrorResponse)
        {

            ChargingStationOperator = null;

            if (!RoamingNetwork.TryGetChargingStationOperatorById(StatusStatement.Signer, out var chargingStationOperator))
            {
                ErrorResponse = $"The charging station operator '{StatusStatement.Signer}' of the status statement is unknown!";
                return false;
            }

            var spelled = StatusStatement.EntityType switch {
                              nameof(ChargingPool)     => chargingStationOperator.TryGetChargingPool   (ChargingPool_Id.   Parse(StatusStatement.EntityId), out var chargingPool)    ? chargingPool.   Id.ToString() : null,
                              nameof(ChargingStation)  => chargingStationOperator.TryGetChargingStation(ChargingStation_Id.Parse(StatusStatement.EntityId), out var chargingStation) ? chargingStation.Id.ToString() : null,
                              _                        => chargingStationOperator.TryGetEVSE           (EVSE_Id.           Parse(StatusStatement.EntityId), out var evse)            ? evse.           Id.ToString() : null
                          };

            if (spelled is null)
            {
                ErrorResponse = $"The {StatusStatement.EntityType} '{StatusStatement.EntityId}' of the status statement is unknown!";
                return false;
            }

            if (!String.Equals(spelled, StatusStatement.EntityId, StringComparison.Ordinal))
            {
                ErrorResponse = $"The status statement names the {StatusStatement.EntityType} '{spelled}' as '{StatusStatement.EntityId}': it has to name it as the roaming network does!";
                return false;
            }

            ChargingStationOperator  = chargingStationOperator;
            ErrorResponse            = null;
            return true;

        }

        /// <summary>
        /// Whether the given version has the entity and the signing key of the given status statement, whose signature was
        /// verified when it was taken.
        /// </summary>
        private static Boolean IsOf(RoamingNetworkStatusStatement  StatusStatement,
                                    RoamingNetwork                 RoamingNetwork)

            => TryGetOperatorOf(StatusStatement, RoamingNetwork, out var chargingStationOperator, out _) &&
               StatusStatement.TryGetSigningKey(chargingStationOperator.SigningKeys, out _, out _);

        private POIStatusStatementResult TakeStatusStatement(RoamingNetworkStatusStatement  StatusStatement,
                                                             out String?                    ErrorResponse)
        {

            var key = ChainOf(StatusStatement);

            if (StatusStatement.Sequence > MaxStatusStatementSequence)
            {
                ErrorResponse = $"The status statement {StatusStatement.Sequence} of the {StatusStatement.EntityType} '{StatusStatement.EntityId}' is beyond the highest sequence, {MaxStatusStatementSequence}!";
                return POIStatusStatementResult.Refused;
            }

            if (statusStatements.TryGetValue(key, out var current))
            {

                if (current.Digest == StatusStatement.Digest)
                {
                    ErrorResponse = null;
                    return POIStatusStatementResult.Known;
                }

                if (StatusStatement.Sequence < current.Sequence)
                {
                    ErrorResponse = $"The {StatusStatement.EntityType} '{StatusStatement.EntityId}' has the status statement {current.Sequence} already, a later one than {StatusStatement.Sequence}!";
                    return POIStatusStatementResult.Outdated;
                }

                if (StatusStatement.Sequence == current.Sequence)
                {
                    ErrorResponse = $"The {StatusStatement.EntityType} '{StatusStatement.EntityId}' has another status statement {current.Sequence}: two statements of one sequence are a split view!";
                    return POIStatusStatementResult.Refused;
                }

                if (StatusStatement.Sequence == current.Sequence + 1 && !StatusStatement.Follows(current))
                {
                    ErrorResponse = $"The status statement {StatusStatement.Sequence} of the {StatusStatement.EntityType} '{StatusStatement.EntityId}' does not name the digest of the statement {current.Sequence} before!";
                    return POIStatusStatementResult.Refused;
                }

                if (StatusStatement.Sequence - current.Sequence > MaxStatusStatementSequenceGap)
                {
                    ErrorResponse = $"The status statement {StatusStatement.Sequence} of the {StatusStatement.EntityType} '{StatusStatement.EntityId}' lies more than {MaxStatusStatementSequenceGap} beyond the current one, {current.Sequence}!";
                    return POIStatusStatementResult.Refused;
                }

                if (StatusStatement.ValidFrom < current.ValidFrom)
                {
                    ErrorResponse = $"The status statement {StatusStatement.Sequence} of the {StatusStatement.EntityType} '{StatusStatement.EntityId}' has validFrom {StatusStatement.ValidFrom.ToISO8601()} before {current.ValidFrom.ToISO8601()} of statement {current.Sequence}!";
                    return POIStatusStatementResult.Refused;
                }

            }

            try
            {
                StoreAppend(RoamingNetworkHistoryLogEntry.ForStatusStatement(StatusStatement));
                CompactIfDue();
            }
            catch (Exception e)
            {
                RaiseStoreError("A status statement can not be stored: " + e.Message, e);
                ErrorResponse = StoreRefused("The status statement");
                return POIStatusStatementResult.Refused;
            }

            TakeStoredStatusStatement(StatusStatement);

            foreach (var subscriber in OnStatusStatement?.GetInvocationList().Cast<OnRoamingNetworkStatusStatementDelegate>() ?? [])
            {
                try
                {
                    subscriber(StatusStatement);
                }
                catch
                { }
            }

            ErrorResponse = null;
            return POIStatusStatementResult.Taken;

        }

        private void TakeStoredStatusStatement(RoamingNetworkStatusStatement StatusStatement)
        {

            var key = ChainOf(StatusStatement);

            if (!statusStatements.TryGetValue(key, out var current) || current.Sequence < StatusStatement.Sequence)
                statusStatements[key] = StatusStatement;

            previousEpochStatusStatements.Remove(key);

            pendingStatusStatements.Add(StatusStatement);

            var pending = pendingStatusPerOperator[StatusStatement.Signer] = pendingStatusPerOperator.GetValueOrDefault(StatusStatement.Signer) + 1;

            if (pending > MaxPendingStatusStatementsPerOperator)
            {
                pendingStatusStatements.RemoveAt(pendingStatusStatements.FindIndex(statement => statement.Signer == StatusStatement.Signer));
                pendingStatusPerOperator[StatusStatement.Signer] = pending - 1;
            }

        }

        private void TakePreviousEpochStatusStatement(RoamingNetworkStatusStatement StatusStatement)
        {

            var key = ChainOf(StatusStatement);

            if (!statusStatements.ContainsKey(key))
                previousEpochStatusStatements[key] = StatusStatement;

        }

        private Boolean TryStateStatusAnew(RoamingNetworkCommitSigner                               Signer,
                                           String                                                   EntityType,
                                           String                                                   EntityId,
                                           String                                                   Status,
                                           String?                                                  AdminStatus,
                                           POIStatusReservation?                                    Reservation,
                                           DateTimeOffset                                           SignedAt,
                                           DateTimeOffset                                           ValidFrom,
                                           DateTimeOffset?                                          ExplicitValidUntil,
                                           Boolean                                                  OnlyWhenChanged,
                                           [NotNullWhen(true)]  out RoamingNetworkStatusStatement?  StatusStatement,
                                           [NotNullWhen(false)] out String?                         ErrorResponse)
        {

            StatusStatement = null;

            var network = Head.RoamingNetwork;

            lock (statusStatementLock)
            {

                var key = ChainOf(EntityType, EntityId);

                statusStatements.TryGetValue(key, out var current);

                if (OnlyWhenChanged &&
                    current is not null &&
                    current.Status      == Status &&
                    current.AdminStatus == AdminStatus &&
                    Equals(current.Reservation, Reservation))
                {
                    ErrorResponse = "The operational status is stated already.";
                    return false;
                }

                var previous = current ?? previousEpochStatusStatements.GetValueOrDefault(key);

                if (previous is not null && previous.Sequence >= MaxStatusStatementSequence)
                {
                    ErrorResponse = $"The chain of status statements of the {EntityType} '{EntityId}' is at its end, {previous.Sequence}!";
                    return false;
                }

                var effectiveValidFrom = current is not null && ValidFrom < current.ValidFrom
                                             ? current.ValidFrom
                                             : ValidFrom;

                var effectiveSignedAt  = SignedAt > effectiveValidFrom
                                             ? effectiveValidFrom
                                             : SignedAt;

                var validUntil         = ExplicitValidUntil ??
                                         (StatusStatementValidity.HasValue
                                              ? effectiveValidFrom + StatusStatementValidity.Value
                                              : null);

                var statement = Signer.StateStatus(RoamingNetworkId,
                                                   EntityType,
                                                   EntityId,
                                                   Status,
                                                   previous is not null ? previous.Sequence + 1 : 0,
                                                   previous?.Digest,
                                                   AdminStatus,
                                                   Reservation,
                                                   effectiveSignedAt,
                                                   effectiveValidFrom,
                                                   validUntil,
                                                   Volatile.Read(ref latestCheckpointForStatus)?.Id);

                if (!CheckStatusStatement(statement, network, statement.SignedAt, out ErrorResponse))
                    return false;

                var result = TakeStatusStatement(statement, out var takeError);

                if (result != POIStatusStatementResult.Taken)
                {
                    ErrorResponse = takeError ?? $"The new status statement is {result}!";
                    return false;
                }

                StatusStatement = statement;
                return true;

            }

        }

        private void OperationalStatusChanged(POIStatusUpdate StatusUpdate)
        {

            if (loading ||
                applyingStatusStatement.Value ||
                StatusStatementSigners.IsDefaultOrEmpty ||
                (StatusUpdate.Kind != POIRuntimeStatusKind.Status && StatusUpdate.Kind != POIRuntimeStatusKind.AdminStatus))
            {
                return;
            }

            if (RoamingNetworkStatusStatement.OperatorOf(StatusUpdate.EntityType, StatusUpdate.EntityId) is not ChargingStationOperator_Id operatorId ||
                StatusStatementSignerOf(operatorId) is not RoamingNetworkCommitSigner signer ||
                CurrentOperationalStatusOf(StatusUpdate.EntityType, StatusUpdate.EntityId) is not var (status, adminStatus))
            {
                return;
            }

            try
            {
                var now = Timestamp.Now;
                var validFrom = StatusUpdate.Timestamp > now ? StatusUpdate.Timestamp : now;
                TryStateStatusAnew(signer,
                                   StatusUpdate.EntityType,
                                   StatusUpdate.EntityId,
                                   status,
                                   adminStatus,
                                   null,
                                   now,
                                   validFrom,
                                   null,
                                   OnlyWhenChanged: true,
                                   out _,
                                   out _);
            }
            catch
            { }

        }

        private RoamingNetworkCommitSigner? StatusStatementSignerOf(ChargingStationOperator_Id OperatorId)
            => StatusStatementSigners.IsDefaultOrEmpty
                   ? null
                   : StatusStatementSigners.FirstOrDefault(signer => signer.Signer == OperatorId.ToString());

        private (String Status, String? AdminStatus)? CurrentOperationalStatusOf(String  EntityType,
                                                                                 String  EntityId)
        {

            if (RoamingNetworkStatusStatement.OperatorOf(EntityType, EntityId) is not ChargingStationOperator_Id operatorId ||
                !Head.RoamingNetwork.TryGetChargingStationOperatorById(operatorId, out var chargingStationOperator))
            {
                return null;
            }

            switch (EntityType)
            {

                case nameof(ChargingPool) when chargingStationOperator.TryGetChargingPool(ChargingPool_Id.Parse(EntityId), out var chargingPool):
                {
                    var status      = chargingPool.CurrentStatus?.Value.ToString() ?? "unspecified";
                    var adminStatus = chargingPool.CurrentAdminStatus?.Value.ToString();
                    return (status, adminStatus);
                }

                case nameof(ChargingStation) when chargingStationOperator.TryGetChargingStation(ChargingStation_Id.Parse(EntityId), out var chargingStation):
                {
                    var status      = chargingStation.CurrentStatus?.Value.ToString() ?? "unspecified";
                    var adminStatus = chargingStation.CurrentAdminStatus?.Value.ToString();
                    return (status, adminStatus);
                }

                case nameof(EVSE) when chargingStationOperator.TryGetEVSE(EVSE_Id.Parse(EntityId), out var evse):
                {
                    var status      = evse.CurrentStatus?.Value.ToString() ?? "unspecified";
                    var adminStatus = evse.CurrentAdminStatus?.Value.ToString();
                    return (status, adminStatus);
                }

                default:
                    return null;

            }

        }

        private IReadOnlyList<RoamingNetworkStatusStatement> StatusStatementsOf(IEnumerable<(String EntityType, String EntityId)> Entities)
        {
            lock (statusStatementLock)
            {
                return [ .. Entities.Select(entity => statusStatements.TryGetValue(ChainOf(entity.EntityType, entity.EntityId), out var statement) ? statement : null).
                                     OfType<RoamingNetworkStatusStatement>() ];
            }
        }

        #endregion


        #region (private) Checkpoint StatusStatements Helpers

        private Boolean CheckCheckpointStatusStatements(RoamingNetworkCheckpoint                                                      Checkpoint,
                                                        IEnumerable<RoamingNetworkStatusStatement>                                    StatusStatements,
                                                        [NotNullWhen(true)]  out IReadOnlyList<RoamingNetworkStatusStatement>?        Ordered,
                                                        [NotNullWhen(false)] out String?                                              ErrorResponse)
        {

            Ordered = null;

            if (Checkpoint.StatusStatementsRoot is null)
            {
                ErrorResponse = $"The checkpoint '{Checkpoint.Id}' names no status statements!";
                return false;
            }

            var ordered = RoamingNetworkStatusStatement.InOrder(StatusStatements);

            if ((UInt64) ordered.Count != Checkpoint.StatusStatementsSize ||
                RoamingNetworkStatusStatement.RootOf(ordered, Checkpoint.IdentificationHash) != Checkpoint.StatusStatementsRoot)
            {
                ErrorResponse = $"The status statements are not those the checkpoint '{Checkpoint.Id}' names!";
                return false;
            }

            var keyVersions = new List<RoamingNetwork>();

            if (TryGetVersion(Checkpoint.CommitId, out var version, out _))
                keyVersions.Add(version);

            if (Checkpoint.PreviousId.HasValue &&
                checkpointIndex.TryGetValue(Checkpoint.PreviousId.Value, out var previousIndex) &&
                TryGetVersion(checkpoints[previousIndex].CommitId, out var previousVersion, out _))
            {
                keyVersions.Add(previousVersion);
            }

            var ofChains = new Dictionary<((String, String) Chain, UInt64 Sequence), String>(ChainSequenceComparer);

            foreach (var statusStatement in ordered)
            {

                if (statusStatement.RoamingNetworkId != RoamingNetworkId)
                {
                    ErrorResponse = $"The status statement {statusStatement.Digest} is one of the roaming network '{statusStatement.RoamingNetworkId}'!";
                    return false;
                }

                if (statusStatement.Sequence > MaxStatusStatementSequence)
                {
                    ErrorResponse = $"The status statement {statusStatement.Digest} of the checkpoint '{Checkpoint.Id}' is beyond the highest sequence, {MaxStatusStatementSequence}!";
                    return false;
                }

                if (ofChains.TryGetValue((ChainOf(statusStatement), statusStatement.Sequence), out var other) && other != statusStatement.Digest)
                {
                    ErrorResponse = $"The checkpoint '{Checkpoint.Id}' names two status statements {statusStatement.Sequence} of the {statusStatement.EntityType} '{statusStatement.EntityId}', {other} and {statusStatement.Digest}: a split view!";
                    return false;
                }

                ofChains[(ChainOf(statusStatement), statusStatement.Sequence)] = statusStatement.Digest;

                if (statusStatement.SignedAt > Checkpoint.CreatedAt)
                {
                    ErrorResponse = $"The status statement {statusStatement.Digest} was signed after the checkpoint '{Checkpoint.Id}' was made!";
                    return false;
                }

                // Signed with an algorithm of the epoch of the checkpoint, as a statement taken by itself (SPECIFICATION.md,
                // sections 11.1 and 12.6), as the price statements are (12.3).
                if (SignatureAlgorithmError(statusStatement.Algorithm, $"the status statement {statusStatement.Digest} of the checkpoint '{Checkpoint.Id}'") is String algorithmError)
                {
                    ErrorResponse = algorithmError;
                    return false;
                }

                var signingKeys = keyVersions.SelectMany(roamingNetwork => roamingNetwork.TryGetChargingStationOperatorById(statusStatement.Signer, out var chargingStationOperator)
                                                                               ? chargingStationOperator.SigningKeys
                                                                               : []).
                                                 DistinctBy(signingKey => signingKey.Id);

                if (!statusStatement.TryVerify(signingKeys, out var verifyError))
                {
                    ErrorResponse = $"The status statement {statusStatement.Digest} of the checkpoint '{Checkpoint.Id}' is invalid: {verifyError}";
                    return false;
                }

            }

            Ordered       = ordered;
            ErrorResponse = null;
            return true;

        }

        private IReadOnlyList<RoamingNetworkStatusStatement> StatusStatementsForCheckpoint(DateTimeOffset CreatedAt)
            => RoamingNetworkStatusStatement.InOrder(pendingStatusStatements.Where(statement => statement.SignedAt <= CreatedAt));

        private void TakeCheckpointStatusStatements(RoamingNetworkCheckpoint_Id                   CheckpointId,
                                                    IReadOnlyList<RoamingNetworkStatusStatement>  Ordered)
        {

            checkpointStatusStatements[CheckpointId] = [ .. Ordered ];

            foreach (var statement in Ordered)
            {
                var key = ChainOf(statement);
                if (!statusStatements.TryGetValue(key, out var current) || current.Sequence < statement.Sequence)
                    statusStatements[key] = statement;
                previousEpochStatusStatements.Remove(key);
            }

            var digests = Ordered.Select(statement => statement.Digest).ToHashSet();

            RemovePendingStatusStatements(statement => digests.Contains(statement.Digest));

        }

        private void PrunePendingStatusStatements(RoamingNetworkCheckpoint Checkpoint)
        {

            RemovePendingStatusStatements(statement => statement.SignedAt <= Checkpoint.CreatedAt);

            Volatile.Write(ref latestCheckpointForStatus, Checkpoint);

        }

        private void RemovePendingStatusStatements(Predicate<RoamingNetworkStatusStatement> Match)
        {

            if (pendingStatusStatements.RemoveAll(Match) == 0)
                return;

            pendingStatusPerOperator.Clear();

            foreach (var statement in pendingStatusStatements)
                pendingStatusPerOperator[statement.Signer] = pendingStatusPerOperator.GetValueOrDefault(statement.Signer) + 1;

        }

        private (IReadOnlyList<RoamingNetworkHistoryLogEntry> Before, IReadOnlyList<RoamingNetworkHistoryLogEntry> After) StatusStatementLogEntries()
        {

            lock (statusStatementLock)
            {

                var ofCheckpoints = checkpointStatusStatements.Values.SelectMany(ordered => ordered).Select(statement => statement.Digest).ToHashSet();
                var pending       = pendingStatusStatements.Select(statement => statement.Digest).ToHashSet();

                var before        = RoamingNetworkStatusStatement.InOrder(previousEpochStatusStatements.Values).
                                                                  Select(RoamingNetworkHistoryLogEntry.ForPreviousEpochStatusStatement).
                                                                  Concat(RoamingNetworkStatusStatement.InOrder(statusStatements.Values.Where(statement => !ofCheckpoints.Contains(statement.Digest) &&
                                                                                                                                                          !pending.      Contains(statement.Digest))).
                                                                         Select(RoamingNetworkHistoryLogEntry.ForStatusStatement)).
                                                                  ToArray();

                var after         = pendingStatusStatements.Select(RoamingNetworkHistoryLogEntry.ForStatusStatement).ToArray();

                return (before, after);

            }

        }

        #endregion

    }

}

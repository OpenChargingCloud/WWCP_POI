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

using System.Globalization;
using System.Diagnostics.CodeAnalysis;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Where a history keeps what it holds, so that it can be loaded again after a restart:
    /// a base, a snapshot of its root, and a log of what happened since, in its order.
    /// </summary>
    /// <remarks>
    /// The history writes commits and signatures before it shows them, and fails when the store fails.
    /// Status updates come often; a store may make them durable in batches.
    /// </remarks>
    public interface IRoamingNetworkHistoryStore : IDisposable
    {

        /// <summary>
        /// The base and the log entries since, or null when the store is empty.
        /// </summary>
        RoamingNetworkHistoryStoreContent? Load();

        /// <summary>
        /// Start an empty store with the given base: a snapshot of the root of a history,
        /// as RoamingNetworkHistory.ToSnapshotJSON writes it.
        /// </summary>
        /// <param name="Snapshot">The snapshot of the root.</param>
        void WriteBase(JObject Snapshot);

        /// <summary>
        /// Append the given entry to the log, durably for commits and signatures.
        /// </summary>
        /// <param name="Entry">The log entry.</param>
        void Append(RoamingNetworkHistoryLogEntry Entry);

        /// <summary>
        /// Replace the base and the log at once, e.g. after the history dropped its older commits:
        /// either all of the new content is there afterwards, or the old one is still.
        /// </summary>
        /// <param name="Snapshot">The snapshot of the new root.</param>
        /// <param name="Entries">The log entries since the new root.</param>
        void Compact(JObject                                     Snapshot,
                     IEnumerable<RoamingNetworkHistoryLogEntry>  Entries);

    }


    /// <summary>
    /// What a store holds: the base and the log entries since, in their order.
    /// </summary>
    /// <param name="Base">The snapshot of the root.</param>
    /// <param name="Entries">The log entries.</param>
    public sealed record RoamingNetworkHistoryStoreContent(JObject                                       Base,
                                                           IReadOnlyList<RoamingNetworkHistoryLogEntry>  Entries);


    /// <summary>
    /// The kind of a log entry.
    /// </summary>
    public enum RoamingNetworkHistoryLogEntryType
    {

        /// <summary>
        /// A commit the history took.
        /// </summary>
        Commit,

        /// <summary>
        /// Signatures added to a commit later.
        /// </summary>
        Signatures,

        /// <summary>
        /// A change of the runtime status.
        /// </summary>
        Status,

        /// <summary>
        /// A checkpoint the history took.
        /// </summary>
        Checkpoint,

        /// <summary>
        /// Signatures added to a checkpoint later.
        /// </summary>
        CheckpointSignatures,

        /// <summary>
        /// A price statement the history took.
        /// </summary>
        PriceStatement,

        /// <summary>
        /// The price statements a checkpoint names, held since.
        /// </summary>
        CheckpointPriceStatements,

        /// <summary>
        /// A change set waiting for the signatures of its owners, with those it has (SPECIFICATION.md, section 4.2).
        /// </summary>
        PendingChangeSet,

        /// <summary>
        /// A change set no longer waiting: withdrawn, or fitting no version.
        /// </summary>
        PendingChangeSetDropped,

        /// <summary>
        /// The last price statement of an entity in an epoch before, not taken along, as its algorithm is not one of this
        /// epoch: the one the next statement of its entity made here follows (SPECIFICATION.md, section 11.4).
        /// </summary>
        PreviousEpochPriceStatement,

        /// <summary>
        /// A change set withdrawn while it waited, and the commit of the version it was made for: it is refused again
        /// until that version is too old for it anyway (SPECIFICATION.md, section 4.2; POI3-ISSUES.md S26).
        /// </summary>
        PendingChangeSetWithdrawn,

        /// <summary>
        /// A candidate key statement of the roaming network operator waiting for the signatures of its quorum, or ready
        /// for its change set to be made (SPECIFICATION.md, section 4.2).
        /// </summary>
        PendingKeyStatement,

        /// <summary>
        /// A candidate key statement no longer waiting: superseded by a new head or expired.
        /// </summary>
        PendingKeyStatementDropped,

        /// <summary>
        /// An operational status statement the history took (SPECIFICATION.md, section 12.6).
        /// </summary>
        StatusStatement,

        /// <summary>
        /// The last operational status statement of an entity in an epoch before, not taken along.
        /// </summary>
        PreviousEpochStatusStatement,

        /// <summary>
        /// The operational status statements a checkpoint names, held since.
        /// </summary>
        CheckpointStatusStatements

    }


    /// <summary>
    /// One entry of the log of a history: a commit, signatures added to one, a status update, a checkpoint,
    /// signatures added to one, a price statement, the price statements of a checkpoint, a change set waiting for
    /// signatures, one no longer waiting, or the last price statement of an entity in an epoch before.
    /// One line of JSON in a file: { type, commit } | { type, commitId, signatures } | { type, statusUpdate } |
    /// { type, checkpoint } | { type, checkpointId, signatures } | { type, priceStatement } |
    /// { type, checkpointId, priceStatements } | { type, changeSet } | { type, changeSetId }.
    /// </summary>
    public sealed class RoamingNetworkHistoryLogEntry
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/historyLogEntry/v1";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of its JSON-LD context, written unless it is embedded.
            /// </summary>
            public const String  Context          = "@context";

            /// <summary>
            /// The property of its kind.
            /// </summary>
            public const String  Type             = "type";

            /// <summary>
            /// The property of the commit of a commit entry.
            /// </summary>
            public const String  Commit           = "commit";

            /// <summary>
            /// The property of the commit of a signatures entry.
            /// </summary>
            public const String  CommitId         = RoamingNetworkCommitSignature.PropertyKeys.CommitId;

            /// <summary>
            /// The property of the signatures of a signatures entry or of a checkpoint signatures entry.
            /// </summary>
            public const String  Signatures       = RoamingNetworkCommitSignature.PropertyKeys.Signatures;

            /// <summary>
            /// The property of the status update of a status entry.
            /// </summary>
            public const String  StatusUpdate     = "statusUpdate";

            /// <summary>
            /// The property of the checkpoint of a checkpoint entry.
            /// </summary>
            public const String  Checkpoint       = "checkpoint";

            /// <summary>
            /// The property of the checkpoint of a checkpoint signatures or a checkpoint price statements entry.
            /// </summary>
            public const String  CheckpointId     = "checkpointId";

            /// <summary>
            /// The property of the price statement of a price statement or a previous epoch price statement entry.
            /// </summary>
            public const String  PriceStatement   = "priceStatement";

            /// <summary>
            /// The property of the price statements of a checkpoint price statements entry.
            /// </summary>
            public const String  PriceStatements  = "priceStatements";

            /// <summary>
            /// The property of the status statement of a status statement or previous epoch status statement entry.
            /// </summary>
            public const String  StatusStatement   = "statusStatement";

            /// <summary>
            /// The property of the status statements of a checkpoint status statements entry.
            /// </summary>
            public const String  StatusStatements  = "statusStatements";

            /// <summary>
            /// The property of the change set of a pending change set entry.
            /// </summary>
            public const String  ChangeSet        = "changeSet";

            /// <summary>
            /// The property of the change set of a pending change set dropped or withdrawn entry.
            /// </summary>
            public const String  ChangeSetId      = "changeSetId";

            /// <summary>
            /// The property of when a change set of a pending change set entry began to wait, by the clock of the server.
            /// </summary>
            public const String  Since            = "since";

            /// <summary>
            /// The property of the signed withdrawal of a pending change set withdrawn entry.
            /// </summary>
            public const String  Withdrawal       = "withdrawal";

            /// <summary>
            /// The property of the key statement of a pending key statement entry.
            /// </summary>
            public const String  KeyStatement     = "keyStatement";

            /// <summary>
            /// The property of the content digest of a pending key statement dropped entry.
            /// </summary>
            public const String  StatementId      = "statementId";

        }

        #endregion


        /// <summary>
        /// The kind of the entry.
        /// </summary>
        public RoamingNetworkHistoryLogEntryType                Type            { get; }

        /// <summary>
        /// The commit of a Commit entry.
        /// </summary>
        public RoamingNetworkCommit?                            Commit          { get; }

        /// <summary>
        /// The commit of a Signatures entry.
        /// </summary>
        public RoamingNetworkCommit_Id?                         CommitId        { get; }

        /// <summary>
        /// The signatures of a Signatures entry.
        /// </summary>
        public IReadOnlyList<RoamingNetworkCommitSignature>     Signatures      { get; }

        /// <summary>
        /// The signatures of the change set of the commit of a Signatures entry, taken before its own (SPECIFICATION.md, section 5.4).
        /// </summary>
        public IReadOnlyList<RoamingNetworkChangeSetSignature>  ChangeSetSignatures  { get; }

        /// <summary>
        /// The status update of a Status entry.
        /// </summary>
        public POIStatusUpdate?                                 StatusUpdate    { get; }

        /// <summary>
        /// The checkpoint of a Checkpoint entry.
        /// </summary>
        public RoamingNetworkCheckpoint?                        Checkpoint      { get; }

        /// <summary>
        /// The checkpoint of a CheckpointSignatures entry.
        /// </summary>
        public RoamingNetworkCheckpoint_Id?                     CheckpointId    { get; }

        /// <summary>
        /// The price statement of a PriceStatement or a PreviousEpochPriceStatement entry.
        /// </summary>
        public RoamingNetworkPriceStatement?                    PriceStatement  { get; }

        /// <summary>
        /// The price statements of a CheckpointPriceStatements entry, in the order of the tree of the checkpoint.
        /// </summary>
        public IReadOnlyList<RoamingNetworkPriceStatement>      PriceStatements { get; }

        /// <summary>
        /// The status statement of a StatusStatement or a PreviousEpochStatusStatement entry.
        /// </summary>
        public RoamingNetworkStatusStatement?                   StatusStatement  { get; }

        /// <summary>
        /// The status statements of a CheckpointStatusStatements entry, in the order of the tree of the checkpoint.
        /// </summary>
        public IReadOnlyList<RoamingNetworkStatusStatement>     StatusStatements { get; }

        /// <summary>
        /// The change set of a PendingChangeSet entry, with the signatures it has.
        /// </summary>
        public RoamingNetworkChangeSet?                         ChangeSet       { get; }

        /// <summary>
        /// The change set of a PendingChangeSetDropped or PendingChangeSetWithdrawn entry.
        /// </summary>
        public ChangeSet_Id?                                    ChangeSetId     { get; }

        /// <summary>
        /// When the change set of a PendingChangeSet entry or the key statement of a PendingKeyStatement entry began to
        /// wait, by the clock of the server; none in a store written before it was kept.
        /// </summary>
        public DateTimeOffset?                                  Since           { get; }

        /// <summary>
        /// The signed withdrawal of a PendingChangeSetWithdrawn entry, when kept.
        /// </summary>
        public RoamingNetworkChangeSetWithdrawal?               Withdrawal      { get; }

        /// <summary>
        /// The key statement of a PendingKeyStatement entry, with the signatures it has.
        /// </summary>
        public RoamingNetworkKeyStatement?                      KeyStatement    { get; }

        /// <summary>
        /// The content digest of the key statement of a PendingKeyStatementDropped entry.
        /// </summary>
        public String?                                          StatementId     { get; }

        #endregion

        #region Constructor(s)

        private RoamingNetworkHistoryLogEntry(RoamingNetworkHistoryLogEntryType             Type,
                                              RoamingNetworkCommit?                         Commit           = null,
                                              RoamingNetworkCommit_Id?                      CommitId         = null,
                                              IReadOnlyList<RoamingNetworkCommitSignature>? Signatures       = null,
                                              POIStatusUpdate?                              StatusUpdate     = null,
                                              RoamingNetworkCheckpoint?                     Checkpoint       = null,
                                              RoamingNetworkCheckpoint_Id?                  CheckpointId     = null,
                                              RoamingNetworkPriceStatement?                 PriceStatement   = null,
                                              IReadOnlyList<RoamingNetworkPriceStatement>?  PriceStatements  = null,
                                              RoamingNetworkChangeSet?                      ChangeSet        = null,
                                              ChangeSet_Id?                                 ChangeSetId      = null,
                                              DateTimeOffset?                               Since            = null,
                                              RoamingNetworkChangeSetWithdrawal?            Withdrawal       = null,
                                              RoamingNetworkKeyStatement?                   KeyStatement     = null,
                                              String?                                       StatementId      = null,
                                              RoamingNetworkStatusStatement?                StatusStatement  = null,
                                              IReadOnlyList<RoamingNetworkStatusStatement>? StatusStatements = null,
                                              IReadOnlyList<RoamingNetworkChangeSetSignature>? ChangeSetSignatures = null)
        {
            this.Type              = Type;
            this.Commit            = Commit;
            this.CommitId          = CommitId;
            this.Signatures        = Signatures ?? [];
            this.ChangeSetSignatures = ChangeSetSignatures ?? [];
            this.StatusUpdate      = StatusUpdate;
            this.Checkpoint        = Checkpoint;
            this.CheckpointId      = CheckpointId;
            this.PriceStatement    = PriceStatement;
            this.PriceStatements   = PriceStatements  ?? [];
            this.StatusStatement   = StatusStatement;
            this.StatusStatements  = StatusStatements ?? [];
            this.ChangeSet         = ChangeSet;
            this.ChangeSetId       = ChangeSetId;
            this.Since             = Since;
            this.Withdrawal        = Withdrawal;
            this.KeyStatement      = KeyStatement;
            this.StatementId       = StatementId;
        }

        /// <summary>
        /// The entry of the given commit.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForCommit(RoamingNetworkCommit Commit)
            => new (RoamingNetworkHistoryLogEntryType.Commit, Commit: Commit);

        /// <summary>
        /// The entry of the given signatures added to the given commit.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForSignatures(RoamingNetworkCommit_Id                            CommitId,
                                                                  IReadOnlyList<RoamingNetworkCommitSignature>       Signatures,
                                                                  IReadOnlyList<RoamingNetworkChangeSetSignature>?   ChangeSetSignatures = null)
            => new (RoamingNetworkHistoryLogEntryType.Signatures, CommitId: CommitId, Signatures: Signatures, ChangeSetSignatures: ChangeSetSignatures);

        /// <summary>
        /// The entry of the given status update.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForStatus(POIStatusUpdate StatusUpdate)
            => new (RoamingNetworkHistoryLogEntryType.Status, StatusUpdate: StatusUpdate);

        /// <summary>
        /// The entry of the given checkpoint.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForCheckpoint(RoamingNetworkCheckpoint Checkpoint)
            => new (RoamingNetworkHistoryLogEntryType.Checkpoint, Checkpoint: Checkpoint);

        /// <summary>
        /// The entry of the given signatures added to the given checkpoint.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForCheckpointSignatures(RoamingNetworkCheckpoint_Id                   CheckpointId,
                                                                           IReadOnlyList<RoamingNetworkCommitSignature>  Signatures)
            => new (RoamingNetworkHistoryLogEntryType.CheckpointSignatures, Signatures: Signatures, CheckpointId: CheckpointId);

        /// <summary>
        /// The entry of the given price statement.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPriceStatement(RoamingNetworkPriceStatement PriceStatement)
            => new (RoamingNetworkHistoryLogEntryType.PriceStatement, PriceStatement: PriceStatement);

        /// <summary>
        /// The entry of the given last price statement of its entity in an epoch before, not taken along.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPreviousEpochPriceStatement(RoamingNetworkPriceStatement PriceStatement)
            => new (RoamingNetworkHistoryLogEntryType.PreviousEpochPriceStatement, PriceStatement: PriceStatement);

        /// <summary>
        /// The entry of the given price statements of the given checkpoint, in the order of its tree.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForCheckpointPriceStatements(RoamingNetworkCheckpoint_Id                  CheckpointId,
                                                                                 IReadOnlyList<RoamingNetworkPriceStatement>  PriceStatements)
            => new (RoamingNetworkHistoryLogEntryType.CheckpointPriceStatements, CheckpointId: CheckpointId, PriceStatements: PriceStatements);

        /// <summary>
        /// The entry of the given operational status statement.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForStatusStatement(RoamingNetworkStatusStatement StatusStatement)
            => new (RoamingNetworkHistoryLogEntryType.StatusStatement, StatusStatement: StatusStatement);

        /// <summary>
        /// The entry of the given last operational status statement of its entity in an epoch before, not taken along.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPreviousEpochStatusStatement(RoamingNetworkStatusStatement StatusStatement)
            => new (RoamingNetworkHistoryLogEntryType.PreviousEpochStatusStatement, StatusStatement: StatusStatement);

        /// <summary>
        /// The entry of the given operational status statements of the given checkpoint, in the order of its tree.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForCheckpointStatusStatements(RoamingNetworkCheckpoint_Id                   CheckpointId,
                                                                                  IReadOnlyList<RoamingNetworkStatusStatement>  StatusStatements)
            => new (RoamingNetworkHistoryLogEntryType.CheckpointStatusStatements, CheckpointId: CheckpointId, StatusStatements: StatusStatements);

        /// <summary>
        /// The entry of the given change set waiting for signatures, with those it has, and since when it waits.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPendingChangeSet(RoamingNetworkChangeSet  ChangeSet,
                                                                        DateTimeOffset?          Since   = null)

            => new (RoamingNetworkHistoryLogEntryType.PendingChangeSet, ChangeSet: ChangeSet, Since: Since);

        /// <summary>
        /// The entry of the given change set no longer waiting for signatures.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPendingChangeSetDropped(ChangeSet_Id ChangeSetId)

            => new (RoamingNetworkHistoryLogEntryType.PendingChangeSetDropped, ChangeSetId: ChangeSetId);

        /// <summary>
        /// The entry of the given change set withdrawn while it waited, of the commit of the version it was made for, and
        /// of its signed withdrawal.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPendingChangeSetWithdrawn(ChangeSet_Id                        ChangeSetId,
                                                                                 RoamingNetworkCommit_Id             MadeFor,
                                                                                 RoamingNetworkChangeSetWithdrawal?  Withdrawal   = null)

            => new (RoamingNetworkHistoryLogEntryType.PendingChangeSetWithdrawn, CommitId: MadeFor, ChangeSetId: ChangeSetId, Withdrawal: Withdrawal);

        /// <summary>
        /// The entry of the given candidate key statement waiting for signatures, or ready, and since when it waits.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPendingKeyStatement(RoamingNetworkKeyStatement  KeyStatement,
                                                                           DateTimeOffset?             Since   = null)

            => new (RoamingNetworkHistoryLogEntryType.PendingKeyStatement, KeyStatement: KeyStatement, Since: Since);

        /// <summary>
        /// The entry of the candidate key statement of the given content digest no longer waiting.
        /// </summary>
        public static RoamingNetworkHistoryLogEntry ForPendingKeyStatementDropped(String StatementId)

            => new (RoamingNetworkHistoryLogEntryType.PendingKeyStatementDropped, StatementId: StatementId);

        #endregion


        #region ToJSON(Embedded = false, CustomLogEntrySerializer = null)

        /// <summary>
        /// Return the JSON representation of this entry.
        /// </summary>
        /// <param name="Embedded">Whether this data structure is embedded into another data structure, or stored.</param>
        /// <param name="CustomLogEntrySerializer">An optional custom serializer of log entries.</param>
        public JObject ToJSON(Boolean                                                          Embedded                   = false,
                              CustomJObjectSerializerDelegate<RoamingNetworkHistoryLogEntry>?  CustomLogEntrySerializer   = null)
        {

            var json = Type switch {

                           RoamingNetworkHistoryLogEntryType.Commit      => new JObject(
                                                                                new JProperty(PropertyKeys.Type,          "commit"),
                                                                                new JProperty(PropertyKeys.Commit,        Commit!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.Signatures  => JSONObject.Create(
                                                                                new JProperty(PropertyKeys.Type,          "signatures"),
                                                                                new JProperty(PropertyKeys.CommitId,      CommitId!.Value.ToString()),
                                                                                new JProperty(PropertyKeys.Signatures,    new JArray(Signatures.Select(signature => signature.ToJSON(Embedded: true)))),
                                                                                ChangeSetSignatures.Count > 0
                                                                                    ? new JProperty(RoamingNetworkCommitSignature.PropertyKeys.ChangeSetSignatures,
                                                                                                    new JArray(ChangeSetSignatures.Select(signature => signature.ToJSON(Embedded: true))))
                                                                                    : null
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.Checkpoint  => new JObject(
                                                                                new JProperty(PropertyKeys.Type,          "checkpoint"),
                                                                                new JProperty(PropertyKeys.Checkpoint,    Checkpoint!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.CheckpointSignatures
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,          "checkpointSignatures"),
                                                                                new JProperty(PropertyKeys.CheckpointId,  CheckpointId!.Value.ToString()),
                                                                                new JProperty(PropertyKeys.Signatures,    new JArray(Signatures.Select(signature => signature.ToJSON(Embedded: true))))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.PriceStatement
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "priceStatement"),
                                                                                new JProperty(PropertyKeys.PriceStatement,   PriceStatement!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.PreviousEpochPriceStatement
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "previousEpochPriceStatement"),
                                                                                new JProperty(PropertyKeys.PriceStatement,   PriceStatement!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.CheckpointPriceStatements
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "checkpointPriceStatements"),
                                                                                new JProperty(PropertyKeys.CheckpointId,     CheckpointId!.Value.ToString()),
                                                                                new JProperty(PropertyKeys.PriceStatements,  new JArray(PriceStatements.Select(priceStatement => priceStatement.ToJSON(Embedded: true))))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.StatusStatement
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "statusStatement"),
                                                                                new JProperty(PropertyKeys.StatusStatement,  StatusStatement!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.PreviousEpochStatusStatement
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "previousEpochStatusStatement"),
                                                                                new JProperty(PropertyKeys.StatusStatement,  StatusStatement!.ToJSON(Embedded: true))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.CheckpointStatusStatements
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,              "checkpointStatusStatements"),
                                                                                new JProperty(PropertyKeys.CheckpointId,      CheckpointId!.Value.ToString()),
                                                                                new JProperty(PropertyKeys.StatusStatements,  new JArray(StatusStatements.Select(statusStatement => statusStatement.ToJSON(Embedded: true))))
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.PendingChangeSet
                                                                         => Since.HasValue
                                                                                ? new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingChangeSet"),
                                                                                      new JProperty(PropertyKeys.ChangeSet,        ChangeSet!.ToJSON(Embedded: true)),
                                                                                      new JProperty(PropertyKeys.Since,            Since.Value.ToISO8601())
                                                                                  )
                                                                                : new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingChangeSet"),
                                                                                      new JProperty(PropertyKeys.ChangeSet,        ChangeSet!.ToJSON(Embedded: true))
                                                                                  ),

                           RoamingNetworkHistoryLogEntryType.PendingChangeSetWithdrawn
                                                                         => Withdrawal is not null
                                                                                ? new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingChangeSetWithdrawn"),
                                                                                      new JProperty(PropertyKeys.ChangeSetId,      ChangeSetId!.Value.ToString()),
                                                                                      new JProperty(PropertyKeys.CommitId,         CommitId!.Value.ToString()),
                                                                                      new JProperty(PropertyKeys.Withdrawal,       Withdrawal.ToJSON(Embedded: true))
                                                                                  )
                                                                                : new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingChangeSetWithdrawn"),
                                                                                      new JProperty(PropertyKeys.ChangeSetId,      ChangeSetId!.Value.ToString()),
                                                                                      new JProperty(PropertyKeys.CommitId,         CommitId!.Value.ToString())
                                                                                  ),

                           RoamingNetworkHistoryLogEntryType.PendingChangeSetDropped
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "pendingChangeSetDropped"),
                                                                                new JProperty(PropertyKeys.ChangeSetId,      ChangeSetId!.Value.ToString())
                                                                            ),

                           RoamingNetworkHistoryLogEntryType.PendingKeyStatement
                                                                         => Since.HasValue
                                                                                ? new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingKeyStatement"),
                                                                                      new JProperty(PropertyKeys.KeyStatement,     KeyStatement!.ToJSON(Embedded: true)),
                                                                                      new JProperty(PropertyKeys.Since,            Since.Value.ToISO8601())
                                                                                  )
                                                                                : new JObject(
                                                                                      new JProperty(PropertyKeys.Type,             "pendingKeyStatement"),
                                                                                      new JProperty(PropertyKeys.KeyStatement,     KeyStatement!.ToJSON(Embedded: true))
                                                                                  ),

                           RoamingNetworkHistoryLogEntryType.PendingKeyStatementDropped
                                                                         => new JObject(
                                                                                new JProperty(PropertyKeys.Type,             "pendingKeyStatementDropped"),
                                                                                new JProperty(PropertyKeys.StatementId,      StatementId!)
                                                                            ),

                           _                                             => new JObject(
                                                                                new JProperty(PropertyKeys.Type,          "status"),
                                                                                new JProperty(PropertyKeys.StatusUpdate,  StatusUpdate!.ToJSON(Embedded: true))
                                                                            )

                       };

            if (!Embedded)
                json.AddFirst(new JProperty(PropertyKeys.Context, JSONLDContext));

            return CustomLogEntrySerializer is not null
                       ? CustomLogEntrySerializer(this, json)
                       : json;

        }

        #endregion

        #region (static) TryParse(JSON, out Entry, out ErrorResponse, Limits = null)

        /// <summary>
        /// Try to parse the given JSON representation of a log entry.
        /// </summary>
        public static Boolean TryParse(JObject                                                   JSON,
                                       [NotNullWhen(true)]  out RoamingNetworkHistoryLogEntry?   Entry,
                                       [NotNullWhen(false)] out String?                          ErrorResponse,
                                       RoamingNetworkChangeSetLimits?                            Limits   = null)
        {

            Entry = null;

            if (JSON[PropertyKeys.Context] is JToken context &&
                !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
            {
                ErrorResponse = $"The JSON-LD context of the log entry must be '{JSONLDContext}'!";
                return false;
            }

            switch (JSON[PropertyKeys.Type]?.Value<String>())
            {

                case "commit":

                    if (JSON[PropertyKeys.Commit] is not JObject commitJSON ||
                        !RoamingNetworkCommit.TryParse(commitJSON, out var commit, out ErrorResponse, Limits))
                    {
                        ErrorResponse = "Invalid commit entry!";
                        return false;
                    }

                    Entry = ForCommit(commit);
                    return true;

                case "signatures":

                    if (!RoamingNetworkCommitSignature.TryParseCommitSignatures(JSON, out var commitId, out var signatures, out var changeSetSignatures, out ErrorResponse))
                        return false;

                    Entry = ForSignatures(commitId, signatures, changeSetSignatures);
                    return true;

                case "status":

                    if (JSON[PropertyKeys.StatusUpdate] is not JObject statusJSON ||
                        !POIStatusUpdate.TryParse(statusJSON, out var statusUpdate, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid status entry!";
                        return false;
                    }

                    Entry = ForStatus(statusUpdate);
                    return true;

                case "checkpoint":

                    if (JSON[PropertyKeys.Checkpoint] is not JObject checkpointJSON ||
                        !RoamingNetworkCheckpoint.TryParse(checkpointJSON, out var checkpoint, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid checkpoint entry!";
                        return false;
                    }

                    Entry = ForCheckpoint(checkpoint);
                    return true;

                case "checkpointSignatures":

                    if (!RoamingNetworkCheckpoint_Id.TryParse(JSON[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var checkpointId))
                    {
                        ErrorResponse = "Invalid checkpoint signatures entry!";
                        return false;
                    }

                    // The same signatures as of a commit, of another checkpoint than one named by its commit.
                    if (!RoamingNetworkCommitSignature.TryParseCommitSignatures(new JObject(
                                                                                    new JProperty(RoamingNetworkCommitSignature.PropertyKeys.CommitId,    checkpointId.ToString()),
                                                                                    new JProperty(RoamingNetworkCommitSignature.PropertyKeys.Signatures,  JSON[PropertyKeys.Signatures])
                                                                                ),
                                                                                out _,
                                                                                out var checkpointSignatures,
                                                                                out ErrorResponse,
                                                                                OfACheckpoint: true))
                    {
                        return false;
                    }

                    Entry = ForCheckpointSignatures(checkpointId, checkpointSignatures);
                    return true;

                case "priceStatement":

                    if (JSON[PropertyKeys.PriceStatement] is not JObject priceStatementJSON ||
                        !RoamingNetworkPriceStatement.TryParse(priceStatementJSON, out var priceStatement, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid price statement entry!";
                        return false;
                    }

                    Entry = ForPriceStatement(priceStatement);
                    return true;

                case "previousEpochPriceStatement":

                    if (JSON[PropertyKeys.PriceStatement] is not JObject previousEpochPriceStatementJSON ||
                        !RoamingNetworkPriceStatement.TryParse(previousEpochPriceStatementJSON, out var previousEpochPriceStatement, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid previous epoch price statement entry!";
                        return false;
                    }

                    Entry = ForPreviousEpochPriceStatement(previousEpochPriceStatement);
                    return true;

                case "checkpointPriceStatements":

                    if (!RoamingNetworkCheckpoint_Id.TryParse(JSON[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var priceStatementsCheckpointId) ||
                        JSON[PropertyKeys.PriceStatements] is not JArray priceStatementsJSON)
                    {
                        ErrorResponse = "Invalid checkpoint price statements entry!";
                        return false;
                    }

                    var priceStatements = new List<RoamingNetworkPriceStatement>();

                    foreach (var checkpointPriceStatementJSON in priceStatementsJSON)
                    {

                        if (checkpointPriceStatementJSON is not JObject checkpointPriceStatementObject ||
                            !RoamingNetworkPriceStatement.TryParse(checkpointPriceStatementObject, out var checkpointPriceStatement, out ErrorResponse))
                        {
                            ErrorResponse = "Invalid checkpoint price statements entry!";
                            return false;
                        }

                        priceStatements.Add(checkpointPriceStatement);

                    }

                    Entry          = ForCheckpointPriceStatements(priceStatementsCheckpointId, priceStatements);
                    ErrorResponse  = null;
                    return true;

                case "pendingChangeSet":

                    if (JSON[PropertyKeys.ChangeSet] is not JObject changeSetJSON ||
                        !RoamingNetworkChangeSet.TryParse(changeSetJSON, out var changeSet, out ErrorResponse, Limits))
                    {
                        ErrorResponse = "Invalid pending change set entry!";
                        return false;
                    }

                    DateTimeOffset? since = null;

                    if (JSON[PropertyKeys.Since] is JToken sinceJSON)
                    {

                        if (sinceJSON.Type != JTokenType.String ||
                            !DateTimeOffset.TryParse(sinceJSON.Value<String>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sinceValue))
                        {
                            ErrorResponse = "Invalid pending change set entry: its 'since' is no timestamp!";
                            return false;
                        }

                        since = sinceValue;

                    }

                    Entry = ForPendingChangeSet(changeSet, since);
                    return true;

                case "pendingChangeSetDropped":

                    if (!ChangeSet_Id.TryParse(JSON[PropertyKeys.ChangeSetId]?.Value<String>() ?? "", out var changeSetId))
                    {
                        ErrorResponse = "Invalid pending change set dropped entry!";
                        return false;
                    }

                    Entry          = ForPendingChangeSetDropped(changeSetId);
                    ErrorResponse  = null;
                    return true;

                case "pendingChangeSetWithdrawn":

                    if (!ChangeSet_Id.           TryParse(JSON[PropertyKeys.ChangeSetId]?.Value<String>() ?? "", out var withdrawnId) ||
                        !RoamingNetworkCommit_Id.TryParse(JSON[PropertyKeys.CommitId]?.   Value<String>() ?? "", out var madeFor))
                    {
                        ErrorResponse = "Invalid pending change set withdrawn entry!";
                        return false;
                    }

                    RoamingNetworkChangeSetWithdrawal? withdrawal = null;

                    if (JSON[PropertyKeys.Withdrawal] is JToken withdrawalJSON)
                    {

                        if (withdrawalJSON is not JObject withdrawalObject ||
                            !RoamingNetworkChangeSetWithdrawal.TryParse(withdrawalObject, out withdrawal, out ErrorResponse))
                        {
                            ErrorResponse = "Invalid pending change set withdrawn entry: its 'withdrawal' is invalid!";
                            return false;
                        }

                    }

                    Entry          = ForPendingChangeSetWithdrawn(withdrawnId, madeFor, withdrawal);
                    ErrorResponse  = null;
                    return true;

                case "pendingKeyStatement":

                    if (JSON[PropertyKeys.KeyStatement] is not JObject keyStatementJSON ||
                        !RoamingNetworkKeyStatement.TryParse(keyStatementJSON, out var keyStatement, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid pending key statement entry!";
                        return false;
                    }

                    DateTimeOffset? keyStatementSince = null;

                    if (JSON[PropertyKeys.Since] is JToken keyStatementSinceJSON)
                    {

                        if (keyStatementSinceJSON.Type != JTokenType.String ||
                            !DateTimeOffset.TryParse(keyStatementSinceJSON.Value<String>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var keyStatementSinceValue))
                        {
                            ErrorResponse = "Invalid pending key statement entry: its 'since' is no timestamp!";
                            return false;
                        }

                        keyStatementSince = keyStatementSinceValue;

                    }

                    Entry          = ForPendingKeyStatement(keyStatement, keyStatementSince);
                    ErrorResponse  = null;
                    return true;

                case "pendingKeyStatementDropped":

                    if (JSON[PropertyKeys.StatementId]?.Type != JTokenType.String ||
                        String.IsNullOrWhiteSpace(JSON[PropertyKeys.StatementId]?.Value<String>()))
                    {
                        ErrorResponse = "Invalid pending key statement dropped entry!";
                        return false;
                    }

                    Entry          = ForPendingKeyStatementDropped(JSON[PropertyKeys.StatementId]!.Value<String>()!);
                    ErrorResponse  = null;
                    return true;

                case "statusStatement":

                    if (JSON[PropertyKeys.StatusStatement] is not JObject statusStatementJSON ||
                        !RoamingNetworkStatusStatement.TryParse(statusStatementJSON, out var statusStatement, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid status statement entry!";
                        return false;
                    }

                    Entry = ForStatusStatement(statusStatement);
                    return true;

                case "previousEpochStatusStatement":

                    if (JSON[PropertyKeys.StatusStatement] is not JObject previousEpochStatusStatementJSON ||
                        !RoamingNetworkStatusStatement.TryParse(previousEpochStatusStatementJSON, out var previousEpochStatusStatement, out ErrorResponse))
                    {
                        ErrorResponse = "Invalid previous epoch status statement entry!";
                        return false;
                    }

                    Entry = ForPreviousEpochStatusStatement(previousEpochStatusStatement);
                    return true;

                case "checkpointStatusStatements":

                    if (!RoamingNetworkCheckpoint_Id.TryParse(JSON[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var statusStatementsCheckpointId) ||
                        JSON[PropertyKeys.StatusStatements] is not JArray statusStatementsJSON)
                    {
                        ErrorResponse = "Invalid checkpoint status statements entry!";
                        return false;
                    }

                    var statusStatements = new List<RoamingNetworkStatusStatement>();

                    foreach (var checkpointStatusStatementJSON in statusStatementsJSON)
                    {

                        if (checkpointStatusStatementJSON is not JObject checkpointStatusStatementObject ||
                            !RoamingNetworkStatusStatement.TryParse(checkpointStatusStatementObject, out var checkpointStatusStatement, out ErrorResponse))
                        {
                            ErrorResponse = "Invalid checkpoint status statements entry!";
                            return false;
                        }

                        statusStatements.Add(checkpointStatusStatement);

                    }

                    Entry          = ForCheckpointStatusStatements(statusStatementsCheckpointId, statusStatements);
                    ErrorResponse  = null;
                    return true;

                default:
                    ErrorResponse = $"Unknown type of log entry '{JSON[PropertyKeys.Type]}'!";
                    return false;

            }

        }

        #endregion

    }

}

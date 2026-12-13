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

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// A store of a history failed, e.g. to keep a status update; the history goes on.
    /// </summary>
    /// <param name="History">The history.</param>
    /// <param name="Description">What failed.</param>
    /// <param name="Exception">The exception, if any.</param>
    public delegate void OnRoamingNetworkHistoryStoreErrorDelegate(RoamingNetworkHistory  History,
                                                                   String                 Description,
                                                                   Exception?             Exception);

    /// <summary>
    /// A compaction of a history began or ceased to wait for the witnesses of its retention.
    /// </summary>
    /// <param name="History">The history.</param>
    /// <param name="Waits">Whether it waits for them now: commits it would drop are kept until enough of them sign a checkpoint.</param>
    /// <param name="Witnessed">How many trusted witness organizations signed the checkpoint it would compact to, if it does wait.</param>
    public delegate void OnRoamingNetworkHistoryCompactionWitnessesDelegate(RoamingNetworkHistory  History,
                                                                            Boolean                Waits,
                                                                            Int32                  Witnessed);


    /// <summary>
    /// The persistence and the retention of a history.
    /// </summary>
    /// <remarks>
    /// A history with a store writes every commit and every signature added later before it shows them, and every
    /// change of the runtime status; loading reads the base, a snapshot of the root, and applies the log again,
    /// checking every commit. Compacting drops the commits before a new root, see RoamingNetworkHistoryRetention,
    /// and replaces the base and the log of the store: the runtime status is folded into the new base.
    /// </remarks>
    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        private IRoamingNetworkHistoryStore?  store;
        private Boolean                       loading;
        private Int64                         logEntries;
        private Int32                         compacting;

        #endregion

        #region Properties

        /// <summary>
        /// The store of this history, if any.
        /// </summary>
        public IRoamingNetworkHistoryStore?     Store
            => Volatile.Read(ref store);

        /// <summary>
        /// What this history keeps; everything, unless given.
        /// </summary>
        public RoamingNetworkHistoryRetention   Retention    { get; set; } = RoamingNetworkHistoryRetention.KeepEverything;

        /// <summary>
        /// The checkpoints whose commit this history may compact to, whether compacted by the size of its log, by a
        /// scheduler or when told to: by default those carrying the quorum of the roaming network operator, every one where
        /// the version of its commit names no operator with signing keys, so no quorum to ask for; a scheduler sets its own
        /// check. Without such a checkpoint, a history with checkpoints drops no commits and only writes its log anew
        /// (SPECIFICATION.md, section 10.6).
        /// </summary>
        public Func<RoamingNetworkCheckpoint, Boolean>  CompactsTo
        {
            get => Volatile.Read(ref compactsTo) ?? CompactsToByDefault;
            set => Volatile.Write(ref compactsTo, value);
        }

        private Func<RoamingNetworkCheckpoint, Boolean>? compactsTo;
        internal CompactionWitnesses?                    SchedulerWitnesses;

        /// <summary>
        /// Whether the last compaction kept commits it would have dropped but for the witnesses of the retention: a checkpoint
        /// carrying the quorum of the roaming network operator is there, but not the witness signatures asked for, so the
        /// store keeps growing until witnesses sign one (SPECIFICATION.md, section 10.6). Found without compacting by
        /// <see cref="CheckCompactionWitnesses"/>, e.g. right after a history was loaded.
        /// </summary>
        public Boolean                          WaitsForCompactionWitnesses
            => Volatile.Read(ref waitsForCompactionWitnesses);

        private Boolean waitsForCompactionWitnesses;

        /// <summary>
        /// The number of entries of the log of the store since its base.
        /// </summary>
        public Int64                            LogEntries
            => Interlocked.Read(ref logEntries);

        #endregion

        #region Events

        /// <summary>
        /// The store failed to keep something the history did not have to refuse, e.g. a status update.
        /// </summary>
        public event OnRoamingNetworkHistoryStoreErrorDelegate? OnStoreError;

        /// <summary>
        /// A compaction began or ceased to wait for the witnesses of the retention, see WaitsForCompactionWitnesses.
        /// </summary>
        public event OnRoamingNetworkHistoryCompactionWitnessesDelegate? OnCompactionWitnesses;

        #endregion


        #region AttachStore(Store, Retention = null)

        /// <summary>
        /// Keep this history in the given store from now on: everything it holds is written, as a new base
        /// when the store is empty, otherwise replacing its content.
        /// </summary>
        /// <param name="Store">The store.</param>
        /// <param name="Retention">What to keep, unless the one so far.</param>
        public void AttachStore(IRoamingNetworkHistoryStore      Store,
                                RoamingNetworkHistoryRetention?  Retention   = null)
        {

            ArgumentNullException.ThrowIfNull(Store);

            lock (historyLock)
            {

                if (Retention is not null)
                    this.Retention = Retention;

                var snapshot  = RootSnapshotJSON();
                var entries   = commits.Skip(1).Select(RoamingNetworkHistoryLogEntry.ForCommit).
                                    Concat(CheckpointLogEntries()).
                                    Concat(PendingChangeSetLogEntries()).
                                    Concat(PendingKeyStatementLogEntries()).
                                    ToArray();

                if (Store.Load() is null)
                {
                    Store.WriteBase(snapshot);
                    foreach (var entry in entries)
                        Store.Append(entry);
                }
                else
                    Store.Compact(snapshot, entries);

                Interlocked.Exchange(ref logEntries, entries.Length);
                Volatile.Write(ref store, Store);

            }

        }

        #endregion

        #region DetachStore()

        /// <summary>
        /// Stop keeping this history in its store, e.g. when another history replaces it there, or before the store is
        /// disposed: a compaction running is waited for, and one due does not start any more.
        /// </summary>
        /// <returns>The store, if there was one.</returns>
        public IRoamingNetworkHistoryStore? DetachStore()
        {
            lock (historyLock)
            {
                return Interlocked.Exchange(ref store, null);
            }
        }

        #endregion

        #region (static) TryLoad(Store, out History, out ErrorResponse, Retention = null, Signers = null, Limits = null, Archive = null)

        /// <summary>
        /// Load a history from the given store: its base, and every log entry again, in their order.
        /// Every commit is checked again: signed by its owners and leading to its ETags; a merge commit, taken as the merge
        /// of its parents when it was stored, by its change set applied to the version of its first parent, leading to its
        /// ETags, not merged once more; its own signatures and the ones added later count as checked. What the whole network
        /// must keep after a commit, its references, what must be unique and what models rate, was checked when it was
        /// committed and is not checked again: it depends on nothing but the version before and the change set, which the
        /// ETags show to be the same. Tips that do not conflict are merged afterwards,
        /// e.g. when a crash came before a merge commit was written. The history keeps the store.
        /// </summary>
        /// <param name="Store">The store.</param>
        /// <param name="History">The history.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="Retention">What to keep; everything, unless given.</param>
        /// <param name="Signers">The keys that sign every commit made here.</param>
        /// <param name="Limits">Optional limits for reading change sets.</param>
        /// <param name="Archive">Where to keep the commits dropped when compacting.</param>
        public static Boolean TryLoad(IRoamingNetworkHistoryStore                       Store,
                                      [NotNullWhen(true)]  out RoamingNetworkHistory?   History,
                                      [NotNullWhen(false)] out String?                  ErrorResponse,
                                      RoamingNetworkHistoryRetention?                   Retention   = null,
                                      IEnumerable<RoamingNetworkCommitSigner>?          Signers     = null,
                                      RoamingNetworkChangeSetLimits?                    Limits      = null,
                                      IRoamingNetworkHistoryArchive?                    Archive     = null)
        {

            History = null;

            RoamingNetworkHistoryStoreContent? content;

            try
            {
                content = Store.Load();
            }
            catch (Exception e)
            {
                ErrorResponse = "The store can not be read: " + e.Message;
                return false;
            }

            if (content is null)
            {
                ErrorResponse = "The store is empty!";
                return false;
            }

            // The runtime status of the base is the one of the head when it was written, also of entities added after the
            // root: taken as it is where the root has them, and once more after the log, for those added since.
            var baseStatus = content.Base[PropertyKeys.RuntimeStatus] as JArray;
            content.Base.Remove(PropertyKeys.RuntimeStatus);

            if (!TryFromSnapshot(content.Base, out var history, out ErrorResponse, Limits))
            {
                ErrorResponse = "Invalid base of the store: " + ErrorResponse;
                return false;
            }

            foreach (var statusJSON in baseStatus?.OfType<JObject>() ?? [])
                if (POIStatusUpdate.TryParse(statusJSON, out var statusUpdate, out _))
                    history.RuntimeStatus.TryUpdate(statusUpdate, out _);

            history.Retention  = Retention ?? RoamingNetworkHistoryRetention.KeepEverything;
            history.Signers    = Signers?.ToImmutableArray() ?? [];
            history.Archive    = Archive;

            lock (history.historyLock)
            {

                history.loading = true;

                try
                {

                    for (var index = 0; index < content.Entries.Count; index++)
                    {

                        var entry = content.Entries[index];

                        switch (entry.Type)
                        {

                            case RoamingNetworkHistoryLogEntryType.Commit:
                                if (!history.TryAppend(entry.Commit!, false, true, out var appendError, null, null, null))
                                {
                                    ErrorResponse = $"Log entry {index}: {appendError}";
                                    return false;
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.Signatures:
                                history.TakeKnownSignatures(entry.CommitId!.Value, entry.Signatures, entry.ChangeSetSignatures);
                                break;

                            case RoamingNetworkHistoryLogEntryType.Checkpoint:
                                history.TakeStoredCheckpoint(entry.Checkpoint!);
                                break;

                            case RoamingNetworkHistoryLogEntryType.CheckpointSignatures:
                                history.TakeStoredCheckpointSignatures(entry.CheckpointId!.Value, entry.Signatures);
                                break;

                            case RoamingNetworkHistoryLogEntryType.PriceStatement:
                                lock (history.priceStatementLock)
                                {
                                    history.TakeStoredPriceStatement(entry.PriceStatement!);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.PreviousEpochPriceStatement:
                                lock (history.priceStatementLock)
                                {
                                    history.TakePreviousEpochPriceStatement(entry.PriceStatement!);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.CheckpointPriceStatements:
                                lock (history.priceStatementLock)
                                {
                                    history.TakeCheckpointPriceStatements(entry.CheckpointId!.Value, entry.PriceStatements);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.StatusStatement:
                                lock (history.statusStatementLock)
                                {
                                    history.TakeStoredStatusStatement(entry.StatusStatement!);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.PreviousEpochStatusStatement:
                                lock (history.statusStatementLock)
                                {
                                    history.TakePreviousEpochStatusStatement(entry.StatusStatement!);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.CheckpointStatusStatements:
                                lock (history.statusStatementLock)
                                {
                                    history.TakeCheckpointStatusStatements(entry.CheckpointId!.Value, entry.StatusStatements);
                                }
                                break;

                            case RoamingNetworkHistoryLogEntryType.PendingChangeSet:
                            case RoamingNetworkHistoryLogEntryType.PendingChangeSetDropped:
                            case RoamingNetworkHistoryLogEntryType.PendingChangeSetWithdrawn:
                                history.TakeStoredPendingChangeSet(entry);
                                break;

                            case RoamingNetworkHistoryLogEntryType.PendingKeyStatement:
                            case RoamingNetworkHistoryLogEntryType.PendingKeyStatementDropped:
                                history.TakeStoredPendingKeyStatement(entry);
                                break;

                            default:
                                history.RuntimeStatus.TryUpdate(entry.StatusUpdate!, out _);
                                break;

                        }

                    }

                    // The status of the base, for the entities added since; not authoritative,
                    // so that a later status of the log stays the current one.
                    foreach (var statusJSON in baseStatus?.OfType<JObject>() ?? [])
                        if (POIStatusUpdate.TryParse(statusJSON, out var statusUpdate, out _))
                            history.RuntimeStatus.TryUpdate(statusUpdate.Kind,
                                                            statusUpdate.EntityType,
                                                            statusUpdate.EntityId,
                                                            statusUpdate.Value,
                                                            statusUpdate.Timestamp,
                                                            out _,
                                                            out _,
                                                            statusUpdate.DataSource);

                }
                finally
                {
                    history.loading = false;
                }

                Interlocked.Exchange(ref history.logEntries, content.Entries.Count);
                Volatile.Write(ref history.store, Store);

                history.PublishPendingChangeSets();
                history.PublishPendingKeyStatements();
                history.RetainVersions();
                history.MergeTips();

            }

            History        = history;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region Compact(out ErrorResponse)

        /// <summary>
        /// Drop the commits before a new root, as the retention allows, and replace the content of the store:
        /// the base becomes a snapshot of the new root with the current runtime status, the log the commits since.
        /// Without commits to drop, the log is still replaced, without its status updates.
        /// </summary>
        /// <param name="ErrorResponse">Why it failed, if it did.</param>
        /// <param name="CompactsTo">The checkpoints whose commit may become the new root, e.g. those carrying the witness
        /// signatures a scheduler waits for; those of the property CompactsTo when null. A history with checkpoints compacts
        /// only to the commit of one of them, and with none of them to no commit (SPECIFICATION.md, section 10.6).</param>
        /// <returns>Whether the history was compacted.</returns>
        public Boolean Compact([NotNullWhen(false)] out String?            ErrorResponse,
                               Func<RoamingNetworkCheckpoint, Boolean>?  CompactsTo   = null)
        {

            lock (historyLock)
            {

                try
                {

                    var newRoot   = FindNewRoot(CompactsTo ?? this.CompactsTo, WaitsForWitnesses: Retention.Witnesses is { Required: > 0 });

                    NoteCompactionWitnesses(CompactsTo is null && Volatile.Read(ref compactsTo) is null, newRoot);

                    var archived  = newRoot.Id == commits[0].Id ? new HashSet<RoamingNetworkCommit_Id>() : Ancestors(newRoot.Id);
                    archived.Remove(newRoot.Id);

                    var keptSet   = newRoot.Id == commits[0].Id
                                        ? commits.Select(commit => commit.Id).ToHashSet()
                                        : DescendantsAndSelf(newRoot.Id);

                    var dropped   = commits.Select(commit => commit.Id).Where(id => !keptSet.Contains(id)).ToHashSet();

                    if (!TryGetVersion(newRoot.Id, out var rootVersion, out ErrorResponse))
                        return false;

                    var kept     = commits.Where(commit => keptSet.Contains(commit.Id)).ToList();

                    if (dropped.Count > 0)
                        RetainKeyStatementsBeforeCompaction(newRoot, rootVersion);

                    // Archived before the store forgets them: canonical ancestors from oldRoot to newRoot.
                    ArchiveDropped(newRoot, archived);

                    // Once durably archived, drop checkpointed statement lists of archived commits from live memory;
                    // PriceStatementsOf / StatusStatementsOf continue serving them transparently from Archive.
                    if (Archive is not null && archived.Count > 0)
                    {
                        var archivedCheckpointIds = checkpoints.Where(cp => archived.Contains(cp.CommitId)).
                                                                Select(cp => cp.Id).
                                                                ToArray();
                        if (archivedCheckpointIds.Length > 0)
                        {
                            lock (priceStatementLock)
                            {
                                foreach (var cpId in archivedCheckpointIds)
                                    checkpointPriceStatements.Remove(cpId);
                            }
                            lock (statusStatementLock)
                            {
                                foreach (var cpId in archivedCheckpointIds)
                                    checkpointStatusStatements.Remove(cpId);
                            }
                        }
                    }

                    // The checkpoints are all kept, also those of the commits dropped: they are the evidence of what was.
                    // The change sets waiting for signatures are kept, too; those fitting no version afterwards are let go.
                    Store?.Compact(SnapshotJSON(newRoot, rootVersion, Head.RoamingNetwork),
                                   kept.Skip(1).Select(RoamingNetworkHistoryLogEntry.ForCommit).
                                       Concat(CheckpointLogEntries()).
                                       Concat(PendingChangeSetLogEntries()).
                                       Concat(PendingKeyStatementLogEntries()));

                    #region Drop them from memory, too

                    if (dropped.Count > 0)
                    {

                        commits.Clear();
                        commitIndex.Clear();
                        committedChangeSets.Clear();

                        foreach (var commitId in dropped)
                            versions.Remove(commitId);

                        foreach (var commit in kept)
                        {
                            commitIndex[commit.Id] = commits.Count;
                            commits.Add(commit);
                            if (commit.ChangeSet is RoamingNetworkChangeSet changeSet && !commit.IsMerge)
                                foreach (var changeSetId in ChangeSetIds(changeSet))
                                    committedChangeSets.TryAdd(changeSetId, commit.Id);
                        }

                        versions[newRoot.Id] = rootVersion;

                        var prunedTips = tips.RemoveAll(tip => !keptSet.Contains(tip)) > 0;

                        if (prunedTips)
                        {
                            foreach (var pair in conflictingTips.Keys.ToArray())
                                if (!tips.Contains(pair.Left) || !tips.Contains(pair.Right))
                                    conflictingTips.Remove(pair);

                            SortTipsLocked(Timestamp.Now);
                            PublishTips();
                            MergeTips();
                        }

                        PublishCommits();

                    }

                    #endregion

                    Interlocked.Exchange(ref logEntries, kept.Count - 1 + checkpoints.Count + pendingChangeSets.Count + pendingKeyStatements.Count);

                    if (dropped.Count > 0)
                        DropUnfittingPendingChangeSets();

                    ErrorResponse = null;
                    return true;

                }
                catch (Exception e)
                {
                    ErrorResponse = "The history can not be compacted: " + e.Message;
                    return false;
                }

            }

        }

        #endregion

        #region CheckCompactionWitnesses()

        /// <summary>
        /// Find out whether a compaction would keep commits only for the witnesses of the retention, as a compaction finds
        /// it out, but without compacting: <see cref="WaitsForCompactionWitnesses"/> is then as after a compaction, and
        /// <see cref="OnCompactionWitnesses"/> is raised where that changed. For a history just loaded, which says nothing
        /// of it until its first compaction otherwise.
        /// </summary>
        /// <returns>Whether it waits for the witnesses.</returns>
        public Boolean CheckCompactionWitnesses()
        {

            lock (historyLock)
            {

                NoteCompactionWitnesses(Volatile.Read(ref compactsTo) is null,
                                        FindNewRoot(CompactsTo, WaitsForWitnesses: Retention.Witnesses is { Required: > 0 }));

                return WaitsForCompactionWitnesses;

            }

        }

        #endregion

        #region (private) CompactsToByDefault(Checkpoint) / NoteCompactionWitnesses(ByDefault, NewRoot)

        /// <summary>
        /// The checkpoints a history compacts to unless told otherwise: those carrying the quorum of the roaming network
        /// operator asked for, and the signatures of the witnesses of the retention, where it names any.
        /// </summary>
        private Boolean CompactsToByDefault(RoamingNetworkCheckpoint Checkpoint)

            => CarriesTheOperatorQuorumAskedFor(Checkpoint)           &&
               (Retention.Witnesses?.Suffice(Checkpoint)               ?? true) &&
               (Volatile.Read(ref SchedulerWitnesses)?.Suffice(Checkpoint) ?? true);

        /// <summary>
        /// Check whether compaction currently waits for witness signatures on an eligible operator-quorum checkpoint.
        /// </summary>
        internal void RefreshCompactionWitnesses()
        {
            lock (historyLock)
            {
                NoteCompactionWitnesses(Volatile.Read(ref compactsTo) is null, commits[0]);
            }
        }

        /// <summary>
        /// Note whether this compaction, to the given new root by default, kept commits only for the witnesses of the
        /// retention or attached scheduler, and say so when that changed.
        /// </summary>
        private void NoteCompactionWitnesses(Boolean ByDefault, RoamingNetworkCommit NewRoot)
        {

            var waits      = false;
            var witnessed  = 0;
            var retWitness = Retention.Witnesses;
            var schWitness = Volatile.Read(ref SchedulerWitnesses);

            if (ByDefault && ((retWitness?.Required ?? 0) > 0 || (schWitness?.Required ?? 0) > 0))
            {

                var unwitnessedRoot = FindNewRoot(CarriesTheOperatorQuorumAskedFor);

                if (unwitnessedRoot.Revision > NewRoot.Revision)
                {
                    waits = true;
                    var rootCheckpoints = checkpoints.Where(checkpoint => checkpoint.CommitId == unwitnessedRoot.Id).ToArray();
                    var active = retWitness is { Required: > 0 } && !rootCheckpoints.Any(retWitness.Suffice)
                                     ? retWitness
                                     : schWitness is { Required: > 0 }
                                           ? schWitness
                                           : retWitness!;

                    witnessed = rootCheckpoints.
                                    Select(active.OrganizationsOn).
                                    DefaultIfEmpty(0).
                                    Max();
                }

            }

            if (waits == Volatile.Read(ref waitsForCompactionWitnesses))
                return;

            Volatile.Write(ref waitsForCompactionWitnesses, waits);

            try
            {
                OnCompactionWitnesses?.Invoke(this, waits, witnessed);
            }
            catch
            { }

        }

        #endregion

        #region (private) FindNewRoot(CompactsTo = null, WaitsForWitnesses = false)

        /// <summary>
        /// The latest commit all tips follow, at least RetainCommits revisions behind the head, that every commit kept follows,
        /// in a history with checkpoints the commit of one of those it may compact to; the root so far, when there is none.
        /// </summary>
        /// <param name="CompactsTo">The checkpoints whose commit may become the new root; every one when null.</param>
        /// <param name="WaitsForWitnesses">Whether the retention asks for witness signatures: a history without checkpoints
        /// then drops no commits, as no witness signed anything (SPECIFICATION.md, section 10.6).</param>
        private RoamingNetworkCommit FindNewRoot(Func<RoamingNetworkCheckpoint, Boolean>?  CompactsTo          = null,
                                                 Boolean                                   WaitsForWitnesses   = false)
        {

            var head = Head.Commit;

            if (Retention.RetainCommits >= head.Revision)
                return commits[0];

            if (WaitsForWitnesses && checkpoints.Count == 0)
                return commits[0];

            var maxRevision        = head.Revision - Retention.RetainCommits;
            var hasCheckpoints     = checkpoints.Count > 0;
            var checkpointCommits  = CompactsTo is null
                                         ? CheckpointCommitIds()
                                         : [ .. checkpoints.Where(CompactsTo).Select(checkpoint => checkpoint.CommitId) ];
            var now                = Timestamp.Now;
            var headQuorumRank     = QuorumAnchoredRevisionOf(head.Id, now);
            var headAncestors      = Ancestors(head.Id);
            var common             = new HashSet<RoamingNetworkCommit_Id>(headAncestors);

            foreach (var tip in tips)
            {

                if (tip == head.Id)
                    continue;

                var ancestors     = Ancestors(tip);
                var tipQuorumRank = QuorumAnchoredRevisionOf(tip, now);

                if (CompareQuorumRank(tipQuorumRank, headQuorumRank) >= 0)
                {
                    common.IntersectWith(ancestors);
                    continue;
                }

                // Without checkpoints, an unquorumed conflicting side branch is pruned only once its fork point is older
                // than MaxRevisionsBehindHead (SPECIFICATION.md, sections 5.3 and 10.6).
                if (!hasCheckpoints)
                {
                    var forkRevision = ancestors.Where(headAncestors.Contains).Max(id => commits[commitIndex[id]].Revision);
                    if (head.Revision <= forkRevision || head.Revision - forkRevision <= MaxRevisionsBehindHead)
                        common.IntersectWith(ancestors);
                }

            }

            var candidates = common.
                                 Select (commitId => commits[commitIndex[commitId]]).
                                 Where  (commit   => commit.Revision <= maxRevision).
                                 // A history with checkpoints compacts only to the commit of one of them (SPECIFICATION.md, section 10.6).
                                 Where  (commit   => !hasCheckpoints || checkpointCommits.Contains(commit.Id)).
                                 ToList();

            candidates.Sort((commit1, commit2) => IsCanonicalOrder(commit1, commit2) ? (commit1.Id == commit2.Id ? 0 : -1) : 1);

            foreach (var candidate in candidates)
            {

                if (candidate.Id == commits[0].Id)
                    break;

                // Every commit kept (candidate and all commits whose ancestry stays at or after candidate) has all its parents kept.
                var keptIds = DescendantsAndSelf(candidate.Id);
                var canonicalDropped = Ancestors(candidate.Id);
                canonicalDropped.Remove(candidate.Id);

                // Ensure no commit on the head's own line merged a side branch from before candidate unless that branch is also dropped cleanly.
                if (headAncestors.Where(id => !canonicalDropped.Contains(id) && id != candidate.Id).
                                  All  (id => commits[commitIndex[id]].ParentIds.All(keptIds.Contains)))
                {
                    return candidate;
                }

            }

            return commits[0];

        }

        #endregion

        #region (private) CompactIfDue()

        /// <summary>
        /// Compact this history in the background once the log of its store is long enough.
        /// </summary>
        private void CompactIfDue()
        {

            if (Store is null || loading || Interlocked.Read(ref logEntries) < Retention.CompactAfterLogEntries)
                return;

            if (Interlocked.CompareExchange(ref compacting, 1, 0) != 0)
                return;

            Task.Run(() => {
                try
                {

                    String? error = null;

                    // Not into a store detached meanwhile, e.g. one disposed when its server stopped.
                    lock (historyLock)
                    {
                        if (Store is not null)
                            Compact(out error);
                    }

                    if (error is not null)
                        RaiseStoreError(error, null);

                }
                finally
                {
                    Interlocked.Exchange(ref compacting, 0);
                }
            });

        }

        #endregion


        #region (private) StoreAppend(Entry)

        /// <summary>
        /// Write the given log entry to the store, unless loading or there is none; failures are thrown.
        /// </summary>
        private void StoreAppend(RoamingNetworkHistoryLogEntry Entry)
        {

            var currentStore = Store;

            if (currentStore is null || loading)
                return;

            currentStore.Append(Entry);
            Interlocked.Increment(ref logEntries);

        }

        #endregion

        #region (private) AppendStatusUpdate(StatusUpdate)

        /// <summary>
        /// Write a change of the runtime status to the store; a failure does not keep the status from changing.
        /// </summary>
        private void AppendStatusUpdate(POIStatusUpdate StatusUpdate)
        {

            try
            {
                StoreAppend(RoamingNetworkHistoryLogEntry.ForStatus(StatusUpdate));
                CompactIfDue();
            }
            catch (Exception e)
            {
                RaiseStoreError("A status update can not be stored: " + e.Message, e);
            }

        }

        #endregion

        #region (private static) StoreRefused(What)

        /// <summary>
        /// What a client is told when the store refused to keep what it sent: no more than that. The reason of the store,
        /// with its file paths, goes to OnStoreError (POI3-ISSUES.md S29).
        /// </summary>
        private static String StoreRefused(String What)

            => $"{What} can not be stored here, for now!";

        #endregion

        #region (private) RaiseStoreError(Description, Exception)

        private void RaiseStoreError(String      Description,
                                     Exception?  Exception)
        {
            try
            {
                OnStoreError?.Invoke(this, Description, Exception);
            }
            catch
            { }
        }

        #endregion

        #region (private) TakeKnownSignatures(CommitId, Signatures)

        /// <summary>
        /// Take signatures of a commit checked before, e.g. from the log of the store, after the signatures of its change set
        /// checked with them.
        /// </summary>
        private void TakeKnownSignatures(RoamingNetworkCommit_Id                          CommitId,
                                         IEnumerable<RoamingNetworkCommitSignature>       Signatures,
                                         IEnumerable<RoamingNetworkChangeSetSignature>?   ChangeSetSignatures = null)
        {

            if (!commitIndex.TryGetValue(CommitId, out var index))
                return;

            var commit = commits[index].WithChangeSetSignatures(ChangeSetSignatures ?? []).
                                        WithSignatures(Signatures);

            commits[index] = commit;
            PublishReplacedCommit(index, commit);

            if (Head.Commit.Id == CommitId)
                Volatile.Write(ref head, Head with { Commit = commit });

            if (Volatile.Read(ref attestedHead).Commit.Id == CommitId)
                Volatile.Write(ref attestedHead, attestedHead with { Commit = commit });

        }

        #endregion


        #region (private) TryGetVersion(CommitId, out RoamingNetwork, out ErrorResponse)

        /// <summary>
        /// The version of the given commit: kept, or calculated again from the closest one kept on the line of its first parents.
        /// </summary>
        private Boolean TryGetVersion(RoamingNetworkCommit_Id                   CommitId,
                                      [NotNullWhen(true)]  out RoamingNetwork?  RoamingNetwork,
                                      [NotNullWhen(false)] out String?          ErrorResponse)

            => TryCalculateVersion(CommitId, versions, HeldLookup, versions, out RoamingNetwork, out ErrorResponse);

        #endregion

        #region (private static) TryCalculateVersion(CommitId, Kept, Lookup, Remember, out RoamingNetwork, out ErrorResponse)

        /// <summary>
        /// The version of the given commit: kept, or calculated again from the closest one kept on the line of its first
        /// parents, as the given lookup finds the commits.
        /// </summary>
        /// <param name="CommitId">The commit.</param>
        /// <param name="Kept">The versions kept.</param>
        /// <param name="Lookup">The commits, by their identifications.</param>
        /// <param name="Remember">Where to keep a version calculated again, e.g. the versions of the history while it is locked; nowhere for a reader.</param>
        /// <param name="RoamingNetwork">The version.</param>
        /// <param name="ErrorResponse">Why it can not be calculated.</param>
        private static Boolean TryCalculateVersion(RoamingNetworkCommit_Id                                          CommitId,
                                                   IReadOnlyDictionary<RoamingNetworkCommit_Id, RoamingNetwork>     Kept,
                                                   Func<RoamingNetworkCommit_Id, RoamingNetworkCommit?>             Lookup,
                                                   IDictionary<RoamingNetworkCommit_Id, RoamingNetwork>?            Remember,
                                                   [NotNullWhen(true)]  out RoamingNetwork?                         RoamingNetwork,
                                                   [NotNullWhen(false)] out String?                                 ErrorResponse)
        {

            if (Kept.TryGetValue(CommitId, out RoamingNetwork))
            {
                ErrorResponse = null;
                return true;
            }

            var line = new Stack<RoamingNetworkCommit>();
            var next = CommitId;

            while (!Kept.TryGetValue(next, out RoamingNetwork))
            {

                if (Lookup(next) is not RoamingNetworkCommit commitOfLine || commitOfLine.ParentId is not RoamingNetworkCommit_Id parentId)
                {
                    ErrorResponse = $"The version of the commit '{CommitId}' can not be calculated here!";
                    return false;
                }

                line.Push(commitOfLine);
                next = parentId;

            }

            while (line.TryPop(out var commit))
            {

                if (!RoamingNetwork.TryApplyKnown(commit.ChangeSet!, out var nextVersion, out ErrorResponse))
                {
                    ErrorResponse = $"The version of the commit '{commit.Id}' can not be calculated again: {ErrorResponse}";
                    RoamingNetwork = null;
                    return false;
                }

                // A merge compared its effective members with both of its parents, and took the runtime status of both.
                if (commit.IsMerge)
                {

                    if (!TryCalculateVersion(commit.ParentIds[1], Kept, Lookup, Remember, out var right, out ErrorResponse))
                    {
                        RoamingNetwork = null;
                        return false;
                    }

                    nextVersion.ShareRuntimeOfMergedParents(RoamingNetwork, right);

                }

                RoamingNetwork = nextVersion;

            }

            if (Remember is not null)
                Remember[CommitId] = RoamingNetwork;

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private) VersionOf(CommitId)

        /// <summary>
        /// The version of the given commit, which must be one this history can calculate.
        /// </summary>
        private RoamingNetwork VersionOf(RoamingNetworkCommit_Id CommitId)

            => TryGetVersion(CommitId, out var roamingNetwork, out var errorResponse)
                   ? roamingNetwork
                   : throw new InvalidOperationException(errorResponse);

        #endregion

        #region (private) RetainVersions()

        /// <summary>
        /// Drop the versions the retention does not keep: all but the root, the tips,
        /// every VersionCheckpointInterval-th revision and the RecentVersions latest commits.
        /// </summary>
        private void RetainVersions()
        {

            if (versions.Count <= (Int64) Retention.RecentVersions + tips.Count + 1)
                return;

            var keep     = new HashSet<RoamingNetworkCommit_Id>(tips) { commits[0].Id };
            var dropped  = new List<RoamingNetworkCommit_Id>();

            for (var index = Math.Max(0, commits.Count - Retention.RecentVersions); index < commits.Count; index++)
                keep.Add(commits[index].Id);

            foreach (var commitId in versions.Keys.ToArray())
                if (!keep.Contains(commitId) &&
                    (Retention.VersionCheckpointInterval == 0 || commits[commitIndex[commitId]].Revision % Retention.VersionCheckpointInterval != 0))
                {
                    versions.Remove(commitId);
                    dropped.Add(commitId);
                }

            if (dropped.Count > 0)
                PublishDroppedVersions(dropped);

        }

        #endregion

        #region (private) FindVersionFor(ChangeSet)

        /// <summary>
        /// The commit whose version the given change set was made for: a tip, the head first,
        /// or else the latest commit having it, also one whose version is calculated again; not one too old (StaleVersionError).
        /// </summary>
        private (RoamingNetworkCommit Commit, RoamingNetwork Version)? FindVersionFor(RoamingNetworkChangeSet ChangeSet)

            => FindVersionFor(ChangeSet, out _);


        /// <summary>
        /// The commit whose version the given change set was made for: a tip, the head first,
        /// or else the latest commit having it, also one whose version is calculated again; not one too old.
        /// </summary>
        /// <param name="ChangeSet">The change set.</param>
        /// <param name="StaleError">Why the version it was made for is too old, when that is the only one it fits (StaleVersionError).</param>
        private (RoamingNetworkCommit Commit, RoamingNetwork Version)? FindVersionFor(RoamingNetworkChangeSet  ChangeSet,
                                                                                    out String?              StaleError)

            => FindVersionFor(ChangeSet, null, out StaleError);


        /// <summary>
        /// The commit whose version the given change set was made for, as FindVersionFor(ChangeSet, out StaleError)
        /// finds it: in the given view, for a reader without the lock, or in the history, while it is locked.
        /// </summary>
        /// <param name="ChangeSet">The change set.</param>
        /// <param name="View">The view of a reader, which calculates a version not kept without keeping it; none while the history is locked.</param>
        /// <param name="StaleError">Why the version it was made for is too old, when that is the only one it fits (StaleVersionError).</param>
        private (RoamingNetworkCommit Commit, RoamingNetwork Version)? FindVersionFor(RoamingNetworkChangeSet  ChangeSet,
                                                                                    ReadView?                View,
                                                                                    out String?              StaleError)
        {

            StaleError = null;

            IReadOnlyList<RoamingNetworkCommit_Id>                        tipIds       = View is null ? tips     : View.Tips;
            IReadOnlyList<RoamingNetworkCommit>                           allCommits   = View is null ? commits  : View.Commits;
            IReadOnlyDictionary<RoamingNetworkCommit_Id, RoamingNetwork>  keptVersions = View is null ? versions : View.Versions;

            foreach (var tip in tipIds)
                if (keptVersions[tip].Fits(ChangeSet))
                {

                    var commit = View is null ? commits[commitIndex[tip]] : View.Commits[View.CommitIndex[tip]];

                    if (StaleVersionError(commit, View) is String tipError)
                    {
                        StaleError ??= tipError;
                        continue;
                    }

                    return (commit, keptVersions[tip]);

                }

            for (var index = allCommits.Count - 1; index >= 0; index--)
            {

                var commit = allCommits[index];

                if (keptVersions.TryGetValue(commit.Id, out var kept))
                {

                    if (!kept.Fits(ChangeSet))
                        continue;

                    if (StaleVersionError(commit, View) is String keptError)
                    {
                        StaleError ??= keptError;
                        continue;
                    }

                    return (commit, kept);

                }

                // Not kept: only when the ETags of the commit name the same version, it is calculated again;
                // too old, it is not even calculated.
                var comparable = ChangeSet.BeforeETags.Where(before => commit.ETags.Any(eTag => eTag.Format == before.Format && eTag.HashAlgorithm == before.HashAlgorithm)).ToArray();

                if (comparable.Length == 0 ||
                    !comparable.All(before => commit.ETags.Contains(before)))
                {
                    continue;
                }

                if (StaleVersionError(commit, View) is String calculatedError)
                {
                    StaleError ??= calculatedError;
                    continue;
                }

                if ((View is null
                         ? TryGetVersion(commit.Id, out var calculated, out _)
                         : TryGetVersion(View, commit.Id, out calculated, out _)) &&
                    calculated.Fits(ChangeSet))
                {
                    return (commit, calculated);
                }

            }

            return null;

        }

        #endregion

        #region (private) RootSnapshotJSON()

        /// <summary>
        /// A snapshot of the root, with the current runtime status: the base of a store.
        /// </summary>
        private JObject RootSnapshotJSON()

            => SnapshotJSON(commits[0], VersionOf(commits[0].Id), Head.RoamingNetwork);

        #endregion

        #region (private) SnapshotJSON(Commit, RoamingNetwork, StatusOf)

        /// <summary>
        /// A snapshot of the given commit and its version, with the floors of the last changes of its effective members,
        /// and with the runtime status of the given version, if any.
        /// </summary>
        private JObject SnapshotJSON(RoamingNetworkCommit  Commit,
                                     RoamingNetwork        RoamingNetwork,
                                     RoamingNetwork?       StatusOf)
        {

            var json = new JObject(
                           new JProperty(PropertyKeys.Timestamp,       Timestamp.Now.ToISO8601()),
                           new JProperty(PropertyKeys.Commit,          Commit.ToJSON(Embedded: true)),
                           new JProperty(PropertyKeys.RoamingNetwork,  RoamingNetwork.ToJSON())
                       );

            if (RoamingNetwork.EffectiveFloorsJSON() is JArray effectiveLastChanges)
                json.Add(PropertyKeys.EffectiveLastChanges, effectiveLastChanges);

            if (StatusOf is not null)
                json.Add(PropertyKeys.RuntimeStatus, new JArray(RoamingNetworkRuntimeStatus.Of(StatusOf).Select(status => status.ToJSON(Embedded: true))));

            if (epoch.Number > 1)
                json.Add(EpochJSONProperty, EpochJSON(epoch, previousEpoch, PreviousEpochProfiles));

            if (RetainedKeyStatementsJSON() is JArray retainedKeyStatementsJSON)
                json.Add(KeyStatementsJSONProperty, retainedKeyStatementsJSON);

            return json;

        }

        #endregion

    }

}

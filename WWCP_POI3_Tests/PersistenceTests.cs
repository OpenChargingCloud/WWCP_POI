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
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.History
{

    /// <summary>
    /// A history kept in a store: written before it is shown, loaded again after a restart, also after a crash.
    /// </summary>
    [TestFixture]
    public class PersistenceTests
    {

        #region Data

        private static readonly DateTimeOffset              Created   = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        private static readonly DateTimeOffset              T0        = DateTimeOffset.Parse("2026-10-12T12:00:00Z");
        private static readonly ChargingStationOperator_Id  GEF       = ChargingStationOperator_Id.Parse("DE*GEF");
        private const           String                      Operator  = nameof(ChargingStationOperator);

        private String? directory;

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "poi3-history-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (directory is not null && Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
            catch
            { }
        }

        #endregion

        #region NewNetwork()

        internal static RoamingNetwork NewNetwork()

            => new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"),
                                  DataSource:                "v1",
                                  Created:                   Created,
                                  ChargingStationOperators:  [ new ChargingStationOperator(GEF, Created: Created) ]).WithKeys();

        #endregion

        #region Change(History, Minutes, Property, Value, Version = null)

        /// <summary>
        /// Commit a change of a property of the roaming network, signed by its owners, to the given version or the head.
        /// </summary>
        internal static RoamingNetworkCommitResult Change(RoamingNetworkHistory  History,
                                                          Int32                  Minutes,
                                                          String                 Property,
                                                          String                 Value,
                                                          RoamingNetwork?        Version   = null)
        {

            var version = Version ?? History.Head.RoamingNetwork;

            return History.Commit(version.CreateSignedChangeSet([ RoamingNetworkChange.UpdateProperty(version, Property, null,
                                                                                                      Property is "name" or "description"
                                                                                                          ? new Newtonsoft.Json.Linq.JObject(new Newtonsoft.Json.Linq.JProperty("en", Value))
                                                                                                          : Value) ],
                                                                 CreatedAt: T0.AddMinutes(Minutes)));

        }

        #endregion

        #region Fill(History)

        /// <summary>
        /// Commits, a merge, a conflict, signatures added later and status updates.
        /// </summary>
        private static void Fill(RoamingNetworkHistory History)
        {

            var root = History.Head.RoamingNetwork;

            // Another server, on the same head; a server takes no conflict from a change set, but from another server.
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(History.ToSnapshotJSON(), out var other, out var snapshotError), Is.True, snapshotError);

            Assert.That(Change(History, 1, "dataSource",  "v2").IsCommitted);
            Assert.That(Change(History, 2, "name",        "Network", root).IsCommitted);   // a branch, merged

            var conflicting = Change(other!, 3, "dataSource", "v3");                        // a branch, conflicting
            Assert.That(conflicting.IsCommitted);
            Assert.That(History.TryAppend(conflicting.Commit!, out var appendError), Is.True, appendError);
            Assert.That(History.Tips, Has.Count.EqualTo(2));

            Assert.That(History.TryAddSignatures(History.Root.Id,
                                                 [ History.Root.CreateSignature(CommitSignatureTests.RNOKey, "rno", COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, SignedAt: T0) ],
                                                 CommitSignatureTests.VerifyCommit,
                                                 out _, out _, out var signatureError),
                        Is.True, signatureError);

            History.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status, Operator, "DE*GEF", "offline",   T0.AddMinutes(4), out _, out _);
            History.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status, Operator, "DE*GEF", "available", T0.AddMinutes(5), out _, out _);

        }

        #endregion

        #region AssertSame(Loaded, Original)

        private static void AssertSame(RoamingNetworkHistory  Loaded,
                                       RoamingNetworkHistory  Original)
        {

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Loaded.Head.Commit.Id,                               Is.EqualTo(Original.Head.Commit.Id));
                Assert.That(Loaded.Tips.Select(tip => tip.Commit.Id),            Is.EqualTo(Original.Tips.Select(tip => tip.Commit.Id)));
                Assert.That(Loaded.Conflicts.Length,                             Is.EqualTo(Original.Conflicts.Length));
                Assert.That(Loaded.Count,                                        Is.EqualTo(Original.Count));
                Assert.That(Loaded.Root.Signatures,                              Is.EqualTo(Original.Root.Signatures));
                Assert.That(Loaded.Head.RoamingNetwork.ETags,                    Is.EqualTo(Original.Head.RoamingNetwork.ETags));

                Assert.That(Loaded.RuntimeStatus.TryGet(POIRuntimeStatusKind.Status, Operator, "DE*GEF", out var status),  Is.True);
                Assert.That(status!.Value,                                       Is.EqualTo("available"));
                Assert.That(status.Timestamp,                                    Is.EqualTo(T0.AddMinutes(5)));

            }

        }

        #endregion


        #region A_history_is_loaded_again_from_its_files()

        [Test]
        public void A_history_is_loaded_again_from_its_files()
        {

            RoamingNetworkHistory original;

            using (var store = new RoamingNetworkHistoryFileStore(directory!))
            {
                original = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
                Fill(original);
                original.DetachStore();
            }

            using var store2 = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store2, out var loaded, out var error), Is.True, error);

            AssertSame(loaded!, original);

            // It goes on in the store.
            Assert.That(Change(loaded!, 9, "description", "Go on").Status,  Is.EqualTo(RoamingNetworkCommitStatus.Committed));
            Assert.That(store2.Load()!.Entries.Count(entry => entry.Type == RoamingNetworkHistoryLogEntryType.Commit),  Is.EqualTo(loaded!.Count - 1));

        }

        #endregion

        #region A_change_of_a_property_the_network_had_not_is_loaded_again()

        /// <summary>
        /// A change set made without an old value expects the value it found: of a property the roaming network has not,
        /// JSON null. Read again from the store, it must still fit the version it was made for.
        /// </summary>
        [Test]
        public void A_change_of_a_property_the_network_had_not_is_loaded_again()
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"),
                                                                          Created:                   Created,
                                                                          ChargingStationOperators:  [ new ChargingStationOperator(GEF, Created: Created) ]).WithKeys(),
                                                       Store: store);

            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var error),  Is.True, error);
            Assert.That(loaded!.Head.RoamingNetwork.DataSource,                                Is.EqualTo("v2"));

        }

        #endregion

        #region A_line_written_only_partly_is_dropped()

        [Test]
        public void A_line_written_only_partly_is_dropped()
        {

            RoamingNetworkHistory original;

            using (var store = new RoamingNetworkHistoryFileStore(directory!))
            {
                original = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
                Fill(original);
                original.DetachStore();
            }

            var log     = Path.Combine(directory!, File.ReadAllText(Path.Combine(directory!, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim(), RoamingNetworkHistoryFileStore.LogFileName);
            var length  = new FileInfo(log).Length;

            // A crash in the middle of a line.
            File.AppendAllText(log, "{\"type\":\"commit\",\"commit\":{\"@id\":\"12", Encoding.UTF8);

            using var store2 = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store2, out var loaded, out var error), Is.True, error);

            AssertSame(loaded!, original);
            Assert.That(new FileInfo(log).Length, Is.EqualTo(length), "The part is cut off.");

        }

        #endregion

        #region A_log_of_lines_longer_than_its_read_buffer_is_read_again()

        /// <summary>
        /// The log is read line by line, in pieces of 64 KiB: commits of more, lines across the pieces, and a line
        /// written only partly at its end.
        /// </summary>
        [Test]
        public void A_log_of_lines_longer_than_its_read_buffer_is_read_again()
        {

            RoamingNetworkHistory original;

            using (var store = new RoamingNetworkHistoryFileStore(directory!))
            {

                original = RoamingNetworkHistory.Start(NewNetwork(), Store: store);

                for (var minutes = 1; minutes <= 5; minutes++)
                    Assert.That(Change(original, minutes, "dataSource", new String((Char) ('a' + minutes), 30000 * minutes)).IsCommitted);

                Fill(original);
                original.DetachStore();

            }

            var log     = Path.Combine(directory!, File.ReadAllText(Path.Combine(directory!, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim(), RoamingNetworkHistoryFileStore.LogFileName);
            var length  = new FileInfo(log).Length;

            Assert.That(length, Is.GreaterThan(3 * 64 * 1024));

            File.AppendAllText(log, "{\"type\":\"commit\",\"commit\":{\"@id\":\"" + new String('1', 100000), Encoding.UTF8);

            using var store2 = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store2, out var loaded, out var error), Is.True, error);

            AssertSame(loaded!, original);
            Assert.That(new FileInfo(log).Length, Is.EqualTo(length), "The part is cut off.");

        }

        #endregion

        #region An_invalid_line_before_the_last_one_is_an_error()

        [Test]
        public void An_invalid_line_before_the_last_one_is_an_error()
        {

            using (var store = new RoamingNetworkHistoryFileStore(directory!))
            {
                var history = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
                Fill(history);
                history.DetachStore();
            }

            var log    = Path.Combine(directory!, File.ReadAllText(Path.Combine(directory!, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim(), RoamingNetworkHistoryFileStore.LogFileName);
            var lines  = File.ReadAllLines(log);
            lines[1]   = "{ broken";
            File.WriteAllLines(log, lines);

            using var store2 = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store2, out _, out var error),  Is.False);
            Assert.That(error,                                                       Does.Contain("line 2"));

        }

        #endregion

        #region A_directory_is_used_by_one_store_at_a_time()

        [Test]
        public void A_directory_is_used_by_one_store_at_a_time()
        {

            using var store = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(() => new RoamingNetworkHistoryFileStore(directory!),
                        Throws.InvalidOperationException.With.Message.Contains("used by another store"));

            Assert.That(() => RoamingNetworkHistory.Start(NewNetwork(), Store: store).DetachStore(),  Throws.Nothing);
            Assert.That(() => store.WriteBase(new Newtonsoft.Json.Linq.JObject()),
                        Throws.InvalidOperationException.With.Message.Contains("is not empty"));

        }

        #endregion

        #region A_commit_the_store_can_not_keep_is_not_taken()

        [Test]
        public void A_commit_the_store_can_not_keep_is_not_taken()
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
            var head     = history.Head.Commit.Id;

            store.BeforeWrite = type => throw new IOException("Disk full");

            var errors   = new List<String>();
            history.OnStoreError += (history, description, exception) => errors.Add(description);

            var result   = Change(history, 1, "dataSource", "v2");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.Status,            Is.EqualTo(RoamingNetworkCommitStatus.Refused));
                // The client is told no more than that; the reason of the store, with its paths, goes to OnStoreError
                // (POI3-ISSUES.md S29).
                Assert.That(result.ErrorResponse,     Does.Contain("can not be stored").And.Not.Contain("Disk full"));
                Assert.That(errors.Single(),          Does.Contain("The commit can not be stored").And.Contain("Disk full"));
                Assert.That(history.Head.Commit.Id,   Is.EqualTo(head));
                Assert.That(history.Count,            Is.EqualTo(1));
            }

        }

        #endregion

        #region A_compacted_store_keeps_the_status_of_entities_added_after_its_root()

        /// <summary>
        /// The base of a compacted store is the snapshot of its new root with the runtime status of the head, also of
        /// entities added by the commits after the root: loaded again, it is taken all the same.
        /// </summary>
        [Test]
        public void A_compacted_store_keeps_the_status_of_entities_added_after_its_root()
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(NewNetwork(),
                                                       Store:      store,
                                                       Retention:  new RoamingNetworkHistoryRetention {
                                                                       RetainCommits              = 1,
                                                                       CompactAfterLogEntries     = Int64.MaxValue,
                                                                       VersionCheckpointInterval  = 1,
                                                                       RecentVersions             = 1
                                                                   });

            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);
            Assert.That(Change(history, 2, "dataSource", "v3").IsCommitted);

            // After the root the compaction finds: one revision behind the head.
            var added = history.Commit(history.Head.RoamingNetwork.CreateSignedChangeSet(
                                           [ RoamingNetworkChange.Add(new ChargingStationOperator(ChargingStationOperator_Id.Parse("DE*NEW"), Created: Created).WithKeys()) ],
                                           CreatedAt: T0.AddMinutes(3)));

            Assert.That(added.IsCommitted, Is.True, added.ErrorResponse);

            history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status, Operator, "DE*NEW", "offline", Created.AddDays(1), out _, out _);
            history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status, Operator, "DE*GEF", "offline", Created.AddDays(1), out _, out _);

            Assert.That(history.Compact(out var compactError),                                   Is.True, compactError);
            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var loadError),  Is.True, loadError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Root.Revision,                                                                                  Is.EqualTo(2));
                Assert.That(loaded!.RuntimeStatus.TryGet(POIRuntimeStatusKind.Status, Operator, "DE*NEW", out var newStatus) ? newStatus.Value : null,  Is.EqualTo("offline"));
                Assert.That(loaded.RuntimeStatus.TryGet(POIRuntimeStatusKind.Status, Operator, "DE*GEF", out var known)    ? known.Value  : null,  Is.EqualTo("offline"));
            }

        }

        #endregion

        #region A_store_detached_is_compacted_no_more()

        /// <summary>
        /// A history compacts in the background, once the log of its store is long enough. Detaching the store, e.g. before
        /// the server stopping disposes it, waits for the compaction running, and none starts into it afterwards: a server
        /// started again on the same files finds them as they were left.
        /// </summary>
        [Test]
        public async Task A_store_detached_is_compacted_no_more()
        {

            using var store  = new CompactionGate();
            var history      = RoamingNetworkHistory.Start(NewNetwork(),
                                                           Store:      store,
                                                           Retention:  new RoamingNetworkHistoryRetention {
                                                                           RetainCommits              = 1,
                                                                           CompactAfterLogEntries     = 2,
                                                                           VersionCheckpointInterval  = 1,
                                                                           RecentVersions             = 1
                                                                       });

            store.Block();

            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);
            Assert.That(Change(history, 2, "dataSource", "v3").IsCommitted);

            // The second commit made the log long enough: compacting in the background, held up in the store.
            Assert.That(store.Entered.Wait(TimeSpan.FromSeconds(10)), Is.True, "No compaction started.");

            var detach = Task.Run(history.DetachStore);

            Assert.That(detach.Wait(TimeSpan.FromMilliseconds(200)), Is.False, "Detached while a compaction was writing into the store.");

            store.Release();

            Assert.That(await detach, Is.SameAs(store));

            var compacted = store.Compactions;

            Assert.That(Change(history, 3, "dataSource", "v4").IsCommitted);
            Assert.That(Change(history, 4, "dataSource", "v5").IsCommitted);
            Assert.That(Change(history, 5, "dataSource", "v6").IsCommitted);

            await Task.Delay(200);

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var loadError), Is.True, loadError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(compacted,               Is.EqualTo(1));
                Assert.That(store.Compactions,       Is.EqualTo(compacted), "Compacted into a store detached.");
                Assert.That(loaded!.Root.Id,         Is.EqualTo(history.Root.Id));
                Assert.That(loaded.Head.Commit.Revision,  Is.EqualTo(2));
            }

        }

        #endregion

        #region A_store_or_archive_disposed_takes_no_compaction(WithArchive)

        /// <summary>
        /// Once disposed, a store and an archive in files take nothing more, as their directories may belong to the ones
        /// of a server started again: a compaction into them fails, and drops nothing, from the files or the history.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void A_store_or_archive_disposed_takes_no_compaction(Boolean WithArchive)
        {

            var store    = new RoamingNetworkHistoryFileStore(directory!);
            var archive  = WithArchive ? new RoamingNetworkHistoryFileArchive(Path.Combine(directory!, "archive")) : null;
            var history  = RoamingNetworkHistory.Start(NewNetwork(),
                                                       Store:      store,
                                                       Retention:  new RoamingNetworkHistoryRetention {
                                                                       RetainCommits              = 1,
                                                                       CompactAfterLogEntries     = Int64.MaxValue,
                                                                       VersionCheckpointInterval  = 1,
                                                                       RecentVersions             = 1
                                                                   },
                                                       Archive:    archive);

            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);
            Assert.That(Change(history, 2, "dataSource", "v3").IsCommitted);

            var root = history.Root.Id;

            if (archive is not null)
                archive.Dispose();
            else
                store.Dispose();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Compact(out var compactError),  Is.False);
                Assert.That(compactError,                           Does.StartWith("The history can not be compacted: "));
                Assert.That(history.Root.Id,                        Is.EqualTo(root), "Dropped from the history all the same.");
            }

            history.DetachStore();
            store.Dispose();

            using var again = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(again, out var loaded, out var loadError), Is.True, loadError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(loaded!.Root.Id,             Is.EqualTo(root));
                Assert.That(loaded.Head.Commit.Revision,  Is.EqualTo(2));
            }

        }

        #endregion

        #region (class) CompactionGate

        /// <summary>
        /// A store in memory whose compactions wait, once blocked, until released.
        /// </summary>
        private sealed class CompactionGate : IRoamingNetworkHistoryStore
        {

            private readonly RoamingNetworkHistoryMemoryStore  store     = new ();
            private readonly ManualResetEventSlim              released  = new (true);
            private          Int32                             compactions;

            public ManualResetEventSlim                        Entered      { get; } = new (false);

            public Int32                                       Compactions
                => Volatile.Read(ref compactions);

            public void Block()
                => released.Reset();

            public void Release()
                => released.Set();

            public RoamingNetworkHistoryStoreContent? Load()
                => store.Load();

            public void WriteBase(Newtonsoft.Json.Linq.JObject Snapshot)
                => store.WriteBase(Snapshot);

            public void Append(RoamingNetworkHistoryLogEntry Entry)
                => store.Append(Entry);

            public void Compact(Newtonsoft.Json.Linq.JObject                 Snapshot,
                                IEnumerable<RoamingNetworkHistoryLogEntry>  Entries)
            {

                Entered.Set();
                released.Wait();

                store.Compact(Snapshot, Entries);
                Interlocked.Increment(ref compactions);

            }

            public void Dispose()
            {
                released.Set();
                store.Dispose();
            }

        }

        #endregion

        #region A_merge_lost_by_a_crash_is_made_again()

        [Test]
        public void A_merge_lost_by_a_crash_is_made_again()
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
            var root     = history.Head.RoamingNetwork;
            var errors   = new List<String>();

            history.OnStoreError += (history, description, exception) => errors.Add(description);

            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);

            // The second commit is stored, its merge commit is not: the crash came in between.
            var commits = 0;
            store.BeforeWrite = type => { if (type == "Commit" && ++commits == 2) throw new IOException("Crash"); };

            Assert.That(Change(history, 2, "name", "Network", root).IsCommitted);

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var error), Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(errors.Single(),               Does.Contain("A merge commit can not be stored"));
                Assert.That(history.Tips,                  Has.Count.EqualTo(2));
                Assert.That(loaded!.Tips,                  Has.Count.EqualTo(1));
                Assert.That(loaded.Head.Commit.IsMerge,    Is.True);
                Assert.That(store.Load()!.Entries.Last().Commit!.Id,  Is.EqualTo(loaded.Head.Commit.Id), "Made again, and stored.");
            }

        }

        #endregion

        #region A_generation_written_only_partly_is_not_used()

        [Test]
        public void A_generation_written_only_partly_is_not_used()
        {

            RoamingNetworkHistory original;

            using (var store = new RoamingNetworkHistoryFileStore(directory!))
            {
                original = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
                Fill(original);
                original.DetachStore();
            }

            // A crash while compacting: the new generation is there only partly, CURRENT still names the old one.
            Directory.CreateDirectory(Path.Combine(directory!, "gen-000002"));
            File.WriteAllText(Path.Combine(directory!, "gen-000002", RoamingNetworkHistoryFileStore.BaseFileName), "{ partly");

            using var store2 = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store2, out var loaded, out var error), Is.True, error);
            AssertSame(loaded!, original);

            // Compacting writes that generation again, completely.
            Assert.That(loaded!.Compact(out var compactError), Is.True, compactError);
            Assert.That(File.ReadAllText(Path.Combine(directory!, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim(),  Is.EqualTo("gen-000002"));
            Assert.That(Directory.Exists(Path.Combine(directory!, "gen-000001")),                                            Is.False);

            loaded.DetachStore();
            store2.Dispose();

            using var store3 = new RoamingNetworkHistoryFileStore(directory!);
            Assert.That(RoamingNetworkHistory.TryLoad(store3, out var again, out var againError), Is.True, againError);
            AssertSame(again!, original);

        }

        #endregion


        #region (private) StoredHistory(Directory)

        /// <summary>
        /// A history in a file store, with a merge commit (Fill), detached from it.
        /// </summary>
        private static RoamingNetworkHistory StoredHistory(String Directory)
        {

            using var store  = new RoamingNetworkHistoryFileStore(Directory);
            var history      = RoamingNetworkHistory.Start(NewNetwork(), Store: store);

            Fill(history);
            history.DetachStore();

            return history;

        }

        #endregion

        #region (private) StoreTamperedMerge(Directory, Original, Tamper)

        /// <summary>
        /// Write the merge commit of a file store again with its change set tampered with, as a commit identified by its
        /// content and leading to the ETags of the merge: the store holds a valid commit which is not the merge of its
        /// parents.
        /// </summary>
        private static void StoreTamperedMerge(String                                                                       Directory,
                                               RoamingNetworkHistory                                                        Original,
                                               Func<RoamingNetworkCommit, RoamingNetworkChangeSet, RoamingNetworkChangeSet>  Tamper)
        {

            var generation  = File.ReadAllText(Path.Combine(Directory, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim();
            var logFile     = Path.Combine(Directory, generation, RoamingNetworkHistoryFileStore.LogFileName);
            var lines       = File.ReadAllLines(logFile);

            RoamingNetworkHistoryStoreContent content;

            using (var store = new RoamingNetworkHistoryFileStore(Directory))
                content = store.Load()!;

            var commits     = content.Entries.Where(entry => entry.Type == RoamingNetworkHistoryLogEntryType.Commit).Select(entry => entry.Commit!).ToArray();
            var merge       = commits.Single(commit => commit.IsMerge);
            var mergeLine   = Array.FindIndex(lines, line => line.Contains(merge.Id.ToString()));

            var tampered    = RoamingNetworkCommit.Merge(commits.Single(commit => commit.Id == merge.ParentIds[0]),
                                                         commits.Single(commit => commit.Id == merge.ParentIds[1]),
                                                         Tamper(merge, merge.ChangeSet!),
                                                         Original.Tips.Single(tip => tip.Commit.Id == merge.Id).RoamingNetwork);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(mergeLine,    Is.GreaterThanOrEqualTo(0));
                Assert.That(tampered.Id,  Is.Not.EqualTo(merge.Id));
            }

            lines[mergeLine] = RoamingNetworkHistoryLogEntry.ForCommit(tampered).ToJSON().ToString(Newtonsoft.Json.Formatting.None);

            File.WriteAllLines(logFile, lines);

        }

        #endregion

        #region (private static) With(ChangeSet, Id = null, Changes = null)

        /// <summary>
        /// The given change set with another identification or other changes.
        /// </summary>
        private static RoamingNetworkChangeSet With(RoamingNetworkChangeSet                 ChangeSet,
                                                    ChangeSet_Id?                           Id        = null,
                                                    ImmutableArray<RoamingNetworkChange>?  Changes   = null)

            => new (Id      ?? ChangeSet.Id,
                    ChangeSet.RoamingNetworkId,
                    ChangeSet.CreatedAt,
                    Changes ?? ChangeSet.Changes,
                    ChangeSet.BeforeETags,
                    ChangeSet.AfterETags,
                    ChangeSet.Description,
                    ChangeSet.Metadata,
                    Preconditions: ChangeSet.Preconditions);

        #endregion


        #region A_stored_merge_commit_leads_to_the_version_it_merged_to()

        /// <summary>
        /// A merge commit read from the store is not merged again: its change set is applied to the version of its first
        /// parent, as when its version is calculated again. The version it leads to is the merge, with its effective tree,
        /// and the history goes on from it.
        /// </summary>
        [Test]
        public void A_stored_merge_commit_leads_to_the_version_it_merged_to()
        {

            var original = StoredHistory(directory!);

            using var store = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var error), Is.True, error);

            AssertSame(loaded!, original);

            var merge          = store.Load()!.Entries.Single(entry => entry.Type == RoamingNetworkHistoryLogEntryType.Commit && entry.Commit!.IsMerge).Commit!;
            var loadedMerge    = loaded!.Tips.Single(tip => tip.Commit.Id == merge.Id).RoamingNetwork;
            var originalMerge  = original.Tips.Single(tip => tip.Commit.Id == merge.Id).RoamingNetwork;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(loadedMerge.ETags,                                        Is.EqualTo(originalMerge.ETags));
                Assert.That(loadedMerge.EffectiveTreeETag(ETagHashAlgorithm.SHA256),  Is.EqualTo(originalMerge.EffectiveTreeETag(ETagHashAlgorithm.SHA256)));
                Assert.That(loadedMerge.DataSource,                                   Is.EqualTo("v2"));
                Assert.That(loadedMerge.Name[Languages.en],                           Is.EqualTo("Network"));
            }

            Assert.That(Change(loaded, 9, "description", "Go on").Status,  Is.EqualTo(RoamingNetworkCommitStatus.Committed));

        }

        #endregion

        #region A_stored_merge_commit_named_as_another_merge_is_refused()

        /// <summary>
        /// A merge commit of the store whose change set is not named as the merge of its parents, in their order, is
        /// refused when the store is loaded, though it leads to the ETags of the merge.
        /// </summary>
        [Test]
        public void A_stored_merge_commit_named_as_another_merge_is_refused()
        {

            var original = StoredHistory(directory!);

            // Named as the merge of its parents the other way round.
            StoreTamperedMerge(directory!,
                               original,
                               (merge, changeSet) => With(changeSet, Id: RoamingNetworkHistory.MergeChangeSetId(merge.ParentIds[1], merge.ParentIds[0])));

            using var tampered = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(tampered, out _, out var error),  Is.False);
            Assert.That(error,                                                          Does.Contain("is not the merge of its parents"));

        }

        #endregion

        #region A_stored_merge_commit_leading_elsewhere_is_refused()

        /// <summary>
        /// A merge commit of the store whose change set does not lead to its after ETags, the ones of the merge, is refused
        /// when the store is loaded.
        /// </summary>
        [Test]
        public void A_stored_merge_commit_leading_elsewhere_is_refused()
        {

            var original = StoredHistory(directory!);

            StoreTamperedMerge(directory!,
                               original,
                               (merge, changeSet) => With(changeSet, Changes: [ .. changeSet.Changes.Select(change => new RoamingNetworkChange(change.Kind,
                                                                                                                                               change.EntityType,
                                                                                                                                               change.EntityId,
                                                                                                                                               change.PropertyName,
                                                                                                                                               change.OldValue,
                                                                                                                                               new JValue("v9"),
                                                                                                                                               change.ParentEntityType,
                                                                                                                                               change.ParentEntityId,
                                                                                                                                               change.ElementPath)) ]));

            using var tampered = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(tampered, out _, out var error),  Is.False);
            Assert.That(error,                                                          Does.Contain("is not the merge of its parents"));

        }

        #endregion

        #region A_stored_merge_commit_keeps_the_status_of_what_it_changes()

        /// <summary>
        /// The version of a merge commit read from the store takes the runtime status of its parents, as the merge did: an
        /// operator the merge changes in the version of its first parent keeps the status it had.
        /// </summary>
        [Test]
        public void A_stored_merge_commit_keeps_the_status_of_what_it_changes()
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(NewNetwork(), Store: store);
            var root     = history.Head.RoamingNetwork;

            // The first parent of the merge, of the higher revision, leaves the operator as it is.
            Assert.That(Change(history, 1, "dataSource", "v2").IsCommitted);
            Assert.That(Change(history, 2, "name",       "Network").IsCommitted);

            history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status, Operator, "DE*GEF", "offline", T0.AddMinutes(3), out _, out _);

            // The second one, made for the root, changes it: the merge changes it in the first one.
            var rootOperator = root.ChargingStationOperators.Single();

            Assert.That(history.Commit(root.CreateSignedChangeSet([ RoamingNetworkChange.UpdateProperty(rootOperator, "dataSource", null, "operator") ],
                                                                  CreatedAt: T0.AddMinutes(4))).IsCommitted);

            Assert.That(history.Head.Commit.IsMerge,  Is.True);
            Assert.That(history.Head.RoamingNetwork.ChargingStationOperators.Single().DataSource,  Is.EqualTo("operator"));

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var error), Is.True, error);

            var original  = history.Head.RoamingNetwork.ChargingStationOperators.Single();
            var reloaded  = loaded!.Head.RoamingNetwork.ChargingStationOperators.Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(loaded.Head.Commit.Id,     Is.EqualTo(history.Head.Commit.Id));
                Assert.That(reloaded.Status.Value,     Is.EqualTo(original.Status.Value));
                Assert.That(reloaded.Status.Timestamp, Is.EqualTo(T0.AddMinutes(3)));
            }

        }

        #endregion


        #region (private) StoreTamperedCommit(Directory, Original, Tamper)

        /// <summary>
        /// Write the commit of the branch which was not merged (the conflicting one of Fill) again with its change set
        /// tampered with, leading to the ETags of that commit: the store holds a commit identified by its content.
        /// </summary>
        private static void StoreTamperedCommit(String                                                                       Directory,
                                                RoamingNetworkHistory                                                        Original,
                                                Func<RoamingNetwork, RoamingNetworkChangeSet, RoamingNetworkChangeSet>        Tamper)
        {

            var generation  = File.ReadAllText(Path.Combine(Directory, RoamingNetworkHistoryFileStore.CurrentFileName)).Trim();
            var logFile     = Path.Combine(Directory, generation, RoamingNetworkHistoryFileStore.LogFileName);
            var lines       = File.ReadAllLines(logFile);

            RoamingNetworkHistoryStoreContent content;

            using (var store = new RoamingNetworkHistoryFileStore(Directory))
                content = store.Load()!;

            var commits     = content.Entries.Where(entry => entry.Type == RoamingNetworkHistoryLogEntryType.Commit).Select(entry => entry.Commit!).ToArray();
            var tip         = Original.Tips.Single(tip => !tip.Commit.IsMerge);
            var commit      = commits.Single(commit => commit.Id == tip.Commit.Id);
            var commitLine  = Array.FindIndex(lines, line => line.Contains(commit.Id.ToString()));

            // Its parent is the root, which the store holds as its base, or a commit of its log.
            var parent      = commit.ParentIds[0] == Original.Root.Id
                                  ? Original.Root
                                  : commits.Single(parent => parent.Id == commit.ParentIds[0]);

            var tampered    = RoamingNetworkCommit.Next(parent,
                                                        Tamper(tip.RoamingNetwork, commit.ChangeSet!),
                                                        tip.RoamingNetwork);

            Assert.That(commitLine, Is.GreaterThanOrEqualTo(0));

            lines[commitLine] = RoamingNetworkHistoryLogEntry.ForCommit(tampered).ToJSON().ToString(Newtonsoft.Json.Formatting.None);

            File.WriteAllLines(logFile, lines);

        }

        #endregion

        #region A_stored_commit_not_signed_by_its_owners_is_refused()

        /// <summary>
        /// A commit read from the store is not checked again for what the whole network must keep after it, but its change
        /// set must still be signed by the owners of what it changes: one whose signatures were removed is refused when the
        /// store is loaded, though it leads to its ETags.
        /// </summary>
        [Test]
        public void A_stored_commit_not_signed_by_its_owners_is_refused()
        {

            var original = StoredHistory(directory!);

            StoreTamperedCommit(directory!,
                                original,
                                (version, changeSet) => changeSet.WithSignatures([]));

            using var tampered = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(tampered, out _, out var error),  Is.False);
            Assert.That(error,                                                          Does.Contain("The change set is unsigned"));

        }

        #endregion

        #region A_stored_commit_leading_elsewhere_is_refused()

        /// <summary>
        /// A commit read from the store, signed by the owners of what it changes, whose change set does not lead to its
        /// after ETags is refused when the store is loaded.
        /// </summary>
        [Test]
        public void A_stored_commit_leading_elsewhere_is_refused()
        {

            var original = StoredHistory(directory!);

            StoreTamperedCommit(directory!,
                                original,
                                (version, changeSet) => With(changeSet, Changes: [ .. changeSet.Changes.Select(change => new RoamingNetworkChange(change.Kind,
                                                                                                                                                change.EntityType,
                                                                                                                                                change.EntityId,
                                                                                                                                                change.PropertyName,
                                                                                                                                                change.OldValue,
                                                                                                                                                new JValue("v9"),
                                                                                                                                                change.ParentEntityType,
                                                                                                                                                change.ParentEntityId,
                                                                                                                                                change.ElementPath)) ]).
                                                           WithContentId().
                                                           SignedByAll(version));

            using var tampered = new RoamingNetworkHistoryFileStore(directory!);

            Assert.That(RoamingNetworkHistory.TryLoad(tampered, out _, out var error),  Is.False);
            Assert.That(error,                                                          Does.Contain("The result does not match the change set"));

        }

        #endregion

    }

}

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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The peer has caught up with the other server, after connecting.
    /// </summary>
    /// <param name="Follower">The peer.</param>
    /// <param name="History">Its history.</param>
    public delegate void OnRoamingNetworkPeerSynchronizedDelegate(RoamingNetworkPeer  Follower,
                                                                      RoamingNetworkHistory   History);

    /// <summary>
    /// The other server pushed something of a topic the peer does not take itself, one of
    /// <see cref="RoamingNetworkPeerOptions.FurtherTopics"/>: a notice. Called between the pushes it takes, in their
    /// order: return quickly.
    /// </summary>
    /// <param name="Follower">The peer.</param>
    /// <param name="Action">The action of the push, e.g. "pendingChangeSet".</param>
    /// <param name="Payload">Its payload, verified by nobody.</param>
    public delegate void OnRoamingNetworkPeerNoticeDelegate(RoamingNetworkPeer  Follower,
                                                            String              Action,
                                                            JObject             Payload);

    /// <summary>
    /// The peer started its history from a snapshot of the other server: at first, anew as its caller asked for, in the
    /// next epoch, or because the other server knew none of its commits and the new history follows them.
    /// </summary>
    /// <param name="Follower">The peer.</param>
    /// <param name="OldHistory">The history before, if any.</param>
    /// <param name="NewHistory">The new history.</param>
    public delegate void OnRoamingNetworkPeerHistoryReplacedDelegate(RoamingNetworkPeer   Follower,
                                                                         RoamingNetworkHistory?   OldHistory,
                                                                         RoamingNetworkHistory    NewHistory);

    /// <summary>
    /// The peer refused to replace its history by one of the other server, e.g. one not proven to follow its head:
    /// it keeps its history with its commits not pushed yet, and asks again later.
    /// </summary>
    /// <param name="Follower">The peer.</param>
    /// <param name="History">The history it keeps.</param>
    /// <param name="Reason">Why it refused.</param>
    public delegate void OnRoamingNetworkPeerHistoryReplacementRefusedDelegate(RoamingNetworkPeer     Follower,
                                                                               RoamingNetworkHistory  History,
                                                                               String                 Reason);

    /// <summary>
    /// Something went wrong; the peer connects again.
    /// </summary>
    /// <param name="Follower">The peer.</param>
    /// <param name="Description">What went wrong.</param>
    /// <param name="Exception">The exception, if any.</param>
    public delegate void OnRoamingNetworkPeerErrorDelegate(RoamingNetworkPeer  Follower,
                                                               String                  Description,
                                                               Exception?              Exception);


    /// <summary>
    /// Keeps the history of a roaming network in sync with another server, over the WebSocket of its history:
    /// there is no leader, both commit, and both merge alike.
    /// </summary>
    /// <remarks>
    /// After connecting it subscribes first, so that nothing gets lost, then starts from a snapshot when it has
    /// no history yet, fetches the commits it misses, naming those it holds, and takes the current runtime status:
    /// from the snapshot, or asked for when it continued its history. Then it pushes the commits the other server
    /// misses, the status it has differently, and every new commit and status update of its own history, if allowed there,
    /// in their order; nothing that came from the other server goes back. The latest status of an entity wins everywhere.
    /// Afterwards it appends the pushed commits; one whose parents it misses, or one only announced,
    /// makes it fetch again. A history it starts from the other server is anchored in the trust anchor of the
    /// roaming network (SPECIFICATION.md, section 10.5). None of its commits known there makes it start again from a
    /// checkpoint only where that is proven to follow its head and tips; else it keeps its history, with the commits
    /// not pushed yet, tells why (OnHistoryReplacementRefused) and asks again later. Starting anew from the other server
    /// regardless is its caller's choice (ResetHistoryAsync).
    /// When the connection breaks it connects again, waiting longer after every failure, and catches up.
    /// Change sets and status updates can also be sent to the other server, which pushes them back.
    /// </remarks>
    public sealed partial class RoamingNetworkPeer : IAsyncDisposable
    {

        #region Data

        /// <summary>
        /// Why a history is started from the other server, and so what it may replace.
        /// </summary>
        private enum Replacement
        {

            /// <summary>
            /// The first one: there is none to replace.
            /// </summary>
            Start,

            /// <summary>
            /// Anew, as the caller asked for: whether it follows the one held or not, but of no epoch before.
            /// </summary>
            Reset,

            /// <summary>
            /// The other server knows none of the commits held: only by one proven to follow them.
            /// </summary>
            Unknown,

            /// <summary>
            /// The next epoch, its final checkpoint not held here: only by one of a later epoch.
            /// </summary>
            NextEpoch

        }

        private readonly RoamingNetworkPeerOptions  options;
        private readonly HashSet<String>            furtherTopicsRefused   = new (StringComparer.Ordinal);
        private readonly TaskCompletionSource           firstSynchronization  = new (TaskCreationOptions.RunContinuationsAsynchronously);
        private          RoamingNetworkHistory?         history;
        private          Connection?                    connection;
        private          CancellationTokenSource?       stop;
        private          Task?                          runner;
        private          Int64                          reconnects;
        private          Boolean                        statusFromSnapshot;

        // The trust anchor as far as the key statements of the other server led it on (FollowKeyStatementsAsync).
        private          RoamingNetworkTrustAnchor?     followedTrustAnchor;

        // A reset asked for by the caller, until the history is replaced; and the wait before connecting again, cut short by it.
        private          TaskCompletionSource?          reset;
        private          CancellationTokenSource?       waiting;

        // The commits taken from the other server: not to be pushed back.
        private readonly ConcurrentDictionary<RoamingNetworkCommit_Id, Byte>  receivedCommits  = [];

        // The peer taking commits or signatures from its other server on this thread: the signatures it adds that way are
        // not pushed back there (CommitSignaturesAdded), those added by anybody else are.
        [ThreadStatic]
        private static RoamingNetworkPeer?                                    taking;

        // The latest status of every entity known at the other server: not to be pushed back.
        private readonly ConcurrentDictionary<(POIRuntimeStatusKind Kind, String EntityType, String EntityId), (DateTimeOffset Timestamp, String Value)>  receivedStatus  = [];

        // While connected: the status updates and price statements queued to be pushed, each once - one made while
        // connecting is seen by its event and by the look at all of them after the watching began.
        private readonly Lock                                                                                          queueLock              = new ();
        private readonly Dictionary<(POIRuntimeStatusKind Kind, String EntityType, String EntityId), (Int64 Timestamp, String Value)>  queuedStatus  = [];
        private readonly HashSet<String>                                                                               queuedPriceStatements   = [];
        private readonly HashSet<String>                                                                               queuedStatusStatements  = [];

        // While connected: the commits and status updates of the watched history to push, in their order.
        private readonly Lock                                                 watchLock        = new ();
        private          Channel<Object>?                                     outgoing;
        private          RoamingNetworkHistory?                               watched;

        #endregion

        #region Properties

        /// <summary>
        /// The URL of the WebSocket of the history of the other server, e.g. ws://server2/RNs/rn1/history/ws.
        /// </summary>
        public Uri                     PeerURL      { get; }

        /// <summary>
        /// The history kept in sync; null until the first snapshot. It is replaced in the next epoch, at a reset, and when the
        /// other server knows none of its commits, only by a history proven to follow them.
        /// </summary>
        public RoamingNetworkHistory?  History
            => Volatile.Read(ref history);

        /// <summary>
        /// Whether the peer is connected to the other server right now.
        /// </summary>
        public Boolean                 IsConnected
            => Volatile.Read(ref connection)?.IsOpen == true;

        /// <summary>
        /// How often the follower connected again.
        /// </summary>
        public Int64                   Reconnects
            => Interlocked.Read(ref reconnects);

        #endregion

        #region Events

        /// <summary>
        /// The follower has caught up with its leader, after connecting.
        /// </summary>
        public event OnRoamingNetworkPeerSynchronizedDelegate?     OnSynchronized;

        /// <summary>
        /// The follower started its history from a snapshot.
        /// </summary>
        public event OnRoamingNetworkPeerHistoryReplacedDelegate?  OnHistoryReplaced;

        /// <summary>
        /// The follower refused to replace its history by one of the other server; it keeps it, and asks again later.
        /// </summary>
        public event OnRoamingNetworkPeerHistoryReplacementRefusedDelegate?  OnHistoryReplacementRefused;

        /// <summary>
        /// Something went wrong; the follower connects again.
        /// </summary>
        public event OnRoamingNetworkPeerErrorDelegate?            OnError;

        /// <summary>
        /// The other server pushed something of one of the further topics, which the follower does not take itself.
        /// </summary>
        public event OnRoamingNetworkPeerNoticeDelegate?           OnNotice;

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a follower of the history behind the given WebSocket URL.
        /// </summary>
        /// <param name="PeerURL">The URL of the WebSocket of the leader's history.</param>
        /// <param name="History">An optional history to continue, e.g. one persisted before; a snapshot otherwise.</param>
        /// <param name="Options">Optional options.</param>
        public RoamingNetworkPeer(Uri                             PeerURL,
                                      RoamingNetworkHistory?          History   = null,
                                      RoamingNetworkPeerOptions?  Options   = null)
        {

            this.PeerURL  = PeerURL;
            this.history    = History;
            this.options    = Options ?? new RoamingNetworkPeerOptions();

        }

        #endregion


        #region StartAsync(CancellationToken = default)

        /// <summary>
        /// Start following, and return once the follower caught up for the first time.
        /// It keeps trying until then; cancel the token to stop waiting, not following.
        /// </summary>
        public async Task StartAsync(CancellationToken CancellationToken = default)
        {

            if (runner is not null)
                throw new InvalidOperationException("The follower has been started already!");

            stop    = new CancellationTokenSource();
            runner  = Task.Run(() => RunAsync(stop.Token));

            await firstSynchronization.Task.WaitAsync(CancellationToken);

        }

        #endregion

        #region StopAsync()

        /// <summary>
        /// Stop following and close the connection.
        /// </summary>
        public async Task StopAsync()
        {

            stop?.Cancel();

            if (runner is not null)
            {
                try
                {
                    await runner;
                }
                catch
                { }
            }

        }

        #endregion

        #region DisposeAsync()

        /// <summary>
        /// Stop following.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            stop?.Dispose();
        }

        #endregion

        #region ResetHistoryAsync(CancellationToken = default)

        /// <summary>
        /// Start the history anew from the other server, as at first: from a checkpoint or a snapshot anchored in the trust
        /// anchor, whether it follows this history or not, e.g. after the other server was restored from a backup. This
        /// DISCARDS what of this history the other server does not hold, e.g. local commits not pushed yet: they are
        /// pushed no more. The history before stays as it is (OnHistoryReplaced), never one of an epoch before. The
        /// connection is opened anew; returns once the history is replaced. Cancel the token to stop waiting, not the
        /// reset.
        /// </summary>
        /// <param name="CancellationToken">An optional cancellation token.</param>
        public async Task ResetHistoryAsync(CancellationToken CancellationToken = default)
        {

            if (runner is null)
                throw new InvalidOperationException("The follower has not been started!");

            var resetting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            resetting     = Interlocked.CompareExchange(ref reset, resetting, null) ?? resetting;

            // Not after the wait before connecting again, nor on the connection open now.
            try
            {
                Volatile.Read(ref waiting)?.Cancel();
            }
            catch (ObjectDisposedException)
            { }

            Volatile.Read(ref connection)?.Abort();

            await resetting.Task.WaitAsync(CancellationToken);

        }

        #endregion


        #region RequestAsync(Action, Payload = null, CancellationToken = default)

        /// <summary>
        /// Send a request to the leader and return its response; a request error is thrown as a POIWebSocketRequestException.
        /// </summary>
        /// <param name="Action">The action.</param>
        /// <param name="Payload">The optional payload.</param>
        /// <param name="CancellationToken">An optional cancellation token.</param>
        public async Task<JObject> RequestAsync(String             Action,
                                                JObject?           Payload             = null,
                                                CancellationToken  CancellationToken   = default)
        {

            var currentConnection = Volatile.Read(ref connection)
                                        ?? throw new InvalidOperationException("The follower is not connected to its leader!");

            var answer = await currentConnection.RequestAsync(Action, Payload ?? [], CancellationToken);

            return answer.IsError
                       ? throw new POIWebSocketRequestException(Action, answer)
                       : answer.GetPayloadJSON() ?? [];

        }

        #endregion

        #region CommitChangeSetAsync(ChangeSet, CancellationToken = default)

        /// <summary>
        /// Submit the given change set, signed by its owners, to the server followed;
        /// it commits it to the version it was made for, and it comes back as a commit.
        /// </summary>
        /// <param name="ChangeSet">A change set, e.g. made against the head of this follower.</param>
        /// <param name="CancellationToken">An optional cancellation token.</param>
        /// <returns>The answer of the server: { status, … }.</returns>
        public Task<JObject> CommitChangeSetAsync(RoamingNetworkChangeSet  ChangeSet,
                                                  CancellationToken        CancellationToken   = default)

            => RequestAsync("commitChangeSet",
                            new JObject(new JProperty(POI_API.PropertyKeys.ChangeSet, ChangeSet.ToJSON(Embedded: true))),
                            CancellationToken);

        #endregion

        #region SignCommitAsync(CommitId, Signatures, CancellationToken = default)

        /// <summary>
        /// Send signatures of a commit to the leader, e.g. the one of a roaming network operator
        /// that checked the data of the commit; they come back as commit signatures.
        /// </summary>
        /// <param name="CommitId">The identification of the commit.</param>
        /// <param name="Signatures">Signatures of the commit, e.g. made by its CreateSignature().</param>
        /// <param name="CancellationToken">An optional cancellation token.</param>
        /// <returns>The answer of the leader: { commitId, signatures, added }.</returns>
        public Task<JObject> SignCommitAsync(RoamingNetworkCommit_Id                     CommitId,
                                             IEnumerable<RoamingNetworkCommitSignature>  Signatures,
                                             CancellationToken                           CancellationToken   = default)

            => RequestAsync("signCommit",
                            new JObject(
                                new JProperty(RoamingNetworkCommitSignature.PropertyKeys.CommitId,    CommitId.ToString()),
                                new JProperty(RoamingNetworkCommitSignature.PropertyKeys.Signatures,  new JArray(Signatures.Select(signature => signature.ToJSON(Embedded: true))))
                            ),
                            CancellationToken);

        #endregion

        #region AddAttestationsAsync(Attestations, CancellationToken = default)

        /// <summary>
        /// Send attestations made here to the other server, e.g. those of a holder of the keys of the roaming network
        /// operator, so that a head there is attested by as many holders as its quorum requires; it takes those whose
        /// signature it verifies, and pushes them to whoever follows it.
        /// </summary>
        /// <param name="Attestations">Attestations of commits the other server holds.</param>
        /// <param name="CancellationToken">An optional cancellation token.</param>
        /// <returns>The answer of the other server: { added, refused }.</returns>
        public Task<JObject> AddAttestationsAsync(IEnumerable<RoamingNetworkAttestation>  Attestations,
                                                  CancellationToken                       CancellationToken   = default)

            => RequestAsync("addAttestations",
                            new JObject(
                                new JProperty(POI_API.PropertyKeys.Attestations,  new JArray(Attestations.Select(attestation => attestation.ToJSON(Embedded: true))))
                            ),
                            CancellationToken);

        #endregion

        #region SetStatusAsync(Kind, EntityType, EntityId, Value, Timestamp = null, DataSource = null, CancellationToken = default)

        /// <summary>
        /// Set a status at the leader; it comes back as a status update.
        /// </summary>
        /// <returns>The answer of the leader: { result, description?, current? }.</returns>
        public Task<JObject> SetStatusAsync(POIRuntimeStatusKind  Kind,
                                            String                EntityType,
                                            String                EntityId,
                                            String                Value,
                                            DateTimeOffset?       Timestamp           = null,
                                            String?               DataSource          = null,
                                            CancellationToken     CancellationToken   = default)
        {

            var payload = new JObject(
                              new JProperty(POIStatusUpdate.PropertyKeys.Kind,        POIStatusUpdate.KindText(Kind)),
                              new JProperty(POIStatusUpdate.PropertyKeys.EntityType,  EntityType),
                              new JProperty(POIStatusUpdate.PropertyKeys.EntityId,    EntityId),
                              new JProperty(POIStatusUpdate.PropertyKeys.Value,       POIStatusUpdate.ValueToJSON(Kind, Value))
                          );

            if (Timestamp.HasValue)
                payload.Add(POIStatusUpdate.PropertyKeys.Timestamp,   Timestamp.Value.ToISO8601());

            if (DataSource is not null)
                payload.Add(POIStatusUpdate.PropertyKeys.DataSource,  DataSource);

            return RequestAsync("setStatus", payload, CancellationToken);

        }

        #endregion


        #region SetPriceStatusAsync(EntityType, EntityId, PriceStatus, Timestamp = null, DataSource = null, CancellationToken = default)

        /// <summary>
        /// Set the price status of a charging pool, charging station or EVSE at the leader; it comes back as a price status update.
        /// </summary>
        /// <returns>The answer of the leader: { result, description?, current? }.</returns>
        public Task<JObject> SetPriceStatusAsync(String             EntityType,
                                                 String             EntityId,
                                                 ChargingPrices     PriceStatus,
                                                 DateTimeOffset?    Timestamp           = null,
                                                 String?            DataSource          = null,
                                                 CancellationToken  CancellationToken   = default)

            => SetStatusAsync(POIRuntimeStatusKind.PriceStatus,
                              EntityType,
                              EntityId,
                              PriceStatus.Text,
                              Timestamp,
                              DataSource,
                              CancellationToken);

        #endregion

        #region SetEnergyStatusAsync(EntityType, EntityId, EnergyStatus, Timestamp = null, DataSource = null, CancellationToken = default)

        /// <summary>
        /// Set the energy status of an EVSE or a charging station at the leader; it comes back as an energy status update.
        /// </summary>
        /// <returns>The answer of the leader: { result, description?, current? }.</returns>
        public Task<JObject> SetEnergyStatusAsync(String             EntityType,
                                                  String             EntityId,
                                                  EnergyInfo         EnergyStatus,
                                                  DateTimeOffset?    Timestamp           = null,
                                                  String?            DataSource          = null,
                                                  CancellationToken  CancellationToken   = default)

            => SetStatusAsync(POIRuntimeStatusKind.EnergyStatus,
                              EntityType,
                              EntityId,
                              POIEnergyStatus.ToText(EnergyStatus),
                              Timestamp,
                              DataSource,
                              CancellationToken);

        #endregion


        #region (private) RunAsync(CancellationToken)

        /// <summary>
        /// Connect, catch up and follow, again and again, until stopped.
        /// </summary>
        private async Task RunAsync(CancellationToken CancellationToken)
        {

            var delay = options.MinReconnectDelay;

            while (!CancellationToken.IsCancellationRequested)
            {

                try
                {

                    await using var currentConnection = await Connection.ConnectAsync(this, CancellationToken);

                    Volatile.Write(ref connection, currentConnection);

                    await SynchronizeAsync(currentConnection, CancellationToken);

                    delay = options.MinReconnectDelay;
                    firstSynchronization.TrySetResult();
                    OnSynchronized?.Invoke(this, History!);

                    // New commits and status updates of this history, made here or taken from elsewhere, go to the other server.
                    var pushes = Channel.CreateUnbounded<Object>(new UnboundedChannelOptions { SingleReader = true });

                    using var following = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);

                    try
                    {

                        lock (queueLock)
                        {
                            queuedStatus.Clear();
                            queuedPriceStatements.Clear();
                            queuedStatusStatements.Clear();
                        }

                        lock (watchLock)
                        {
                            outgoing = pushes;
                            Watch(History);
                        }

                        // The status set here while not connected, or differently than there.
                        if (options.PushStatus)
                            foreach (var statusUpdate in History!.RuntimeStatus.All)
                                QueueStatus(statusUpdate, pushes.Writer);

                        // The price statements taken here while not connected, or not known there.
                        if (options.PushPriceStatements)
                            PushMissingPriceStatements(pushes.Writer);

                        // The operational status statements taken here while not connected, or not known there.
                        if (options.PushStatusStatements)
                            PushMissingStatusStatements(pushes.Writer);

                        // The pending change sets, withdrawals and candidate key statements waiting here that the other server misses.
                        if (options.PushPendingChangeSets)
                            PushMissingPendingChangeSets(pushes.Writer);

                        if (options.PushPendingKeyStatements)
                            PushMissingPendingKeyStatements(pushes.Writer);

                        // Root attestations of the head made or taken here that the other server misses.
                        if (options.PushAttestations)
                            PushMissingAttestations(pushes.Writer);

                        var pushing = options.PushCommits || options.PushStatus || options.PushCheckpoints || options.PushPriceStatements ||
                                      options.PushStatusStatements || options.PushPendingChangeSets || options.PushPendingKeyStatements || options.PushAttestations
                                          ? PushAsync(currentConnection, pushes.Reader, following.Token)
                                          : Task.CompletedTask;

                        try
                        {
                            await FollowAsync(currentConnection, CancellationToken);
                        }
                        finally
                        {
                            following.Cancel();
                            try { await pushing; } catch { }
                        }

                    }
                    finally
                    {
                        lock (watchLock)
                        {
                            outgoing = null;
                            Watch(null);
                        }
                    }

                }
                catch (OperationCanceledException) when (CancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception e)
                {
                    RaiseError($"Following '{PeerURL}' failed: {e.Message}", e);
                }
                finally
                {
                    Volatile.Write(ref connection, null);
                }

                if (CancellationToken.IsCancellationRequested)
                    break;

                Interlocked.Increment(ref reconnects);

                // A reset asked for does not wait.
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken))
                {

                    Interlocked.Exchange(ref waiting, wait);

                    try
                    {
                        if (Volatile.Read(ref reset) is null)
                            await Task.Delay(delay, wait.Token);
                    }
                    catch (OperationCanceledException) when (!CancellationToken.IsCancellationRequested)
                    { }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    finally
                    {
                        Interlocked.CompareExchange(ref waiting, null, wait);
                    }

                }

                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, options.MaxReconnectDelay.Ticks));

            }

            firstSynchronization.TrySetCanceled();

        }

        #endregion

        #region (private) SynchronizeAsync(Connection, CancellationToken)

        /// <summary>
        /// Subscribe, start from a snapshot if needed, catch up, and take the current runtime status.
        /// </summary>
        private async Task SynchronizeAsync(Connection         Connection,
                                            CancellationToken  CancellationToken)
        {

            // First, so that nothing published from now on gets lost:
            // pushes wait in the connection until they are taken below.
            var topics = new JArray(options.PushCompleteCommits
                                        ? POI_API.CommitsTopic
                                        : POI_API.CommitAnnouncementsTopic,
                                    POI_API.CommitSignaturesTopic);

            if (options.FollowStatus)
            {
                topics.Add(POI_API.AdminStatusUpdatesTopic);
                topics.Add(POI_API.StatusUpdatesTopic);
                topics.Add(POI_API.EnergyStatusUpdatesTopic);
                topics.Add(POI_API.PriceStatusUpdatesTopic);
            }

            if (options.FollowCheckpoints)
            {
                topics.Add(POI_API.CheckpointsTopic);
                topics.Add(POI_API.CheckpointSignaturesTopic);
            }

            if (options.VerifyAttestation is not null)
                topics.Add(POI_API.AttestationsTopic);

            if (options.FollowPriceStatements)
                topics.Add(POI_API.PriceStatementsTopic);

            if (options.FollowPendingChangeSets)
                topics.Add(POI_API.PendingChangeSetsTopic);

            await Expect(Connection, "subscribe", new JObject(new JProperty(POIWebSocketServer.PropertyKeys.Topics, topics)), CancellationToken);

            if (options.FollowPendingKeyStatements)
                await Connection.RequestAsync("subscribe",
                                              new JObject(new JProperty(POIWebSocketServer.PropertyKeys.Topics, new JArray(POI_API.PendingKeyStatementsTopic))),
                                              CancellationToken);

            if (options.FollowStatusStatements)
                await Connection.RequestAsync("subscribe",
                                              new JObject(new JProperty(POIWebSocketServer.PropertyKeys.Topics, new JArray(POI_API.StatusStatementsTopic))),
                                              CancellationToken);

            // Each alone: the other server may not know one of them, which is no reason not to follow it.
            foreach (var furtherTopic in options.FurtherTopics ?? [])
            {

                var subscribed = await Connection.RequestAsync("subscribe",
                                                               new JObject(new JProperty(POIWebSocketServer.PropertyKeys.Topics, new JArray(furtherTopic))),
                                                               CancellationToken);

                if (subscribed.IsError && !furtherTopicsRefused.Contains(furtherTopic))
                {
                    furtherTopicsRefused.Add(furtherTopic);
                    RaiseError($"The other server does not let subscribe to the topic '{furtherTopic}': it is followed without it.", null);
                }

            }

            statusFromSnapshot = false;

            if (History is null)
                await StartFromSnapshotAsync(Connection, Replacement.Start, CancellationToken);

            // Anew, as the caller asked for.
            else if (Volatile.Read(ref reset) is not null)
                await StartFromSnapshotAsync(Connection, Replacement.Reset, CancellationToken);

            // In the epoch of the other server, from the final checkpoint of the one before.
            else
                await FollowEpochAsync(Connection, CancellationToken);

            await CatchUpAsync(Connection, CancellationToken);

            // Before pushing missing commits: merging pending co-signatures from the other server may complete a quorum and
            // commit locally, and PushMissingCommitsAsync then sends that commit back right away.
            if (options.FollowPendingKeyStatements || options.PushPendingKeyStatements)
                await SynchronizePendingKeyStatementsAsync(Connection, CancellationToken);

            if (options.FollowPendingChangeSets || options.PushPendingChangeSets)
                await SynchronizePendingChangeSetsAsync(Connection, CancellationToken);

            if (options.PushCommits || options.ExchangeSignaturesOfLatestCommits > 0)
            {

                var have = await HaveIdsAsync(Connection, options.PushCommits, CancellationToken);

                if (options.PushCommits)
                    await PushMissingCommitsAsync(Connection, have, CancellationToken);

                // After the commits: the other server holds what was pushed.
                if (options.ExchangeSignaturesOfLatestCommits > 0)
                    await ExchangeCommitSignaturesAsync(Connection, have, CancellationToken);

            }

            // After the commits: a checkpoint names commits, which must be there first.
            if (options.FollowCheckpoints || options.PushCheckpoints)
                await SynchronizeCheckpointsAsync(Connection, CancellationToken);

            // After the commits as well: an attestation names a commit.
            if (options.VerifyAttestation is not null || options.PushAttestations)
                await SynchronizeAttestationsAsync(Connection, CancellationToken);

            // After the commits as well: a price statement names an entity.
            if (options.FollowPriceStatements || options.PushPriceStatements)
                await SynchronizePriceStatementsAsync(Connection, CancellationToken);

            if (options.FollowStatusStatements || options.PushStatusStatements)
                await SynchronizeStatusStatementsAsync(Connection, CancellationToken);

            // A snapshot brought the runtime status of its moment; what changed since was pushed.
            // Without following it, the status there is still asked for: to push only what differs.
            if (options.FollowStatus ? !statusFromSnapshot : options.PushStatus)
            {

                var runtimeStatus = await Expect(Connection, "runtimeStatus", [], CancellationToken);

                foreach (var statusJSON in runtimeStatus[POI_API.PropertyKeys.RuntimeStatus]?.OfType<JObject>() ?? [])
                {
                    if (options.FollowStatus)
                        TakeStatusUpdate(statusJSON);

                    else if (POIStatusUpdate.TryParse(statusJSON, out var statusUpdate, out _))
                        Received(statusUpdate);
                }

            }

        }

        #endregion

        #region (private) FollowAsync(Connection, CancellationToken)

        /// <summary>
        /// Take the pushes of the leader, in their order, until the connection ends.
        /// </summary>
        private async Task FollowAsync(Connection         Connection,
                                       CancellationToken  CancellationToken)
        {

            await foreach (var push in Connection.Pushes.Reader.ReadAllAsync(CancellationToken))
            {

                var payloads = push.GetPayloadJSON()?[POIWebSocketServer.PropertyKeys.Batch] is JArray batch
                                   ? batch.OfType<JObject>().ToArray()
                                   : [ push.GetPayloadJSON() ?? [] ];

                foreach (var payload in payloads)
                {
                    switch (push.Action)
                    {

                        case "commit":
                            await TakeCommitAsync(Connection, payload, CancellationToken);
                            break;

                        case "commitSignatures":
                            TakeCommitSignatures(payload);
                            break;

                        case "checkpoint":
                            await TakeCheckpointAsync(Connection, payload, CancellationToken);
                            break;

                        case "checkpointSignatures":
                            TakeCheckpointSignatures(payload);
                            break;

                        case "attestation":
                            TakeAttestation(payload);
                            break;

                        case "priceStatement":
                            TakePriceStatement(payload);
                            break;

                        case "statusStatement":
                            TakeStatusStatement(payload);
                            break;

                        case "pendingChangeSet" when options.FollowPendingChangeSets:
                            TakePendingChangeSet(payload);
                            if (options.FurtherTopics?.Contains(POI_API.PendingChangeSetsTopic) == true)
                                NotifyFurtherTopic(push.Action, payload);
                            break;

                        case "pendingKeyStatement" when options.FollowPendingKeyStatements:
                            TakePendingKeyStatement(payload);
                            if (options.FurtherTopics?.Contains(POI_API.PendingKeyStatementsTopic) == true)
                                NotifyFurtherTopic(push.Action, payload);
                            break;

                        case "commitAnnouncement":
                            if (payload[RoamingNetworkCommitSignature.PropertyKeys.CommitId]?.Value<String>() is not String commitIdText ||
                                !RoamingNetworkCommit_Id.TryParse(commitIdText, out var commitId) ||
                                !History!.Contains(commitId))
                            {
                                await CatchUpAsync(Connection, CancellationToken);
                            }
                            break;

                        case "statusUpdate":
                        case "adminStatusUpdate":
                        case "energyStatusUpdate":
                        case "priceStatusUpdate":
                            TakeStatusUpdate(payload);
                            break;

                        // Of a further topic: a notice for whoever asked for it.
                        default:
                            NotifyFurtherTopic(push.Action, payload);
                            break;

                    }
                }

            }

        }

        #endregion

        #region (private) TakeCommitAsync(Connection, CommitJSON, CancellationToken)

        /// <summary>
        /// Append a pushed commit, or catch up when it does not follow the head.
        /// </summary>
        private async Task TakeCommitAsync(Connection         Connection,
                                           JObject            CommitJSON,
                                           CancellationToken  CancellationToken)
        {

            var currentHistory = History!;

            if (RoamingNetworkCommit.TryParse(CommitJSON, out var commit, out _, options.ChangeSetLimits))
            {

                receivedCommits.TryAdd(commit.Id, 0);

                // A commit held already only brings signatures in addition; one whose parents are all held is appended.
                if ((currentHistory.Contains(commit.Id) || commit.ParentIds.All(currentHistory.Contains)) &&
                    Taking(() => currentHistory.TryAppend(commit, out _, options.VerifyChangeSetSignature, options.VerifyCommitSignature, options.RequiredSignatureRoles)))
                {

                    // Held here with signatures it lacks there, e.g. committed here at the same time: pushed back with them.
                    if (options.PushCommits &&
                        currentHistory.TryGetCommit(commit.Id, out var held) &&
                        HasSignaturesLackingIn(held, commit))
                    {
                        Volatile.Read(ref outgoing)?.Writer.TryWrite(held);
                    }

                    return;

                }

            }

            // Missed, unreadable or not appendable: ask for everything missing here.
            await CatchUpAsync(Connection, CancellationToken);

        }

        #endregion

        #region (private) TakeCommitSignatures(SignaturesJSON)

        /// <summary>
        /// Take the new signatures of a commit, e.g. of a roaming network operator, after the signatures of its change set
        /// the other server holds, which they name (SPECIFICATION.md, section 5.4).
        /// A commit not held yet brings them along when it is fetched.
        /// </summary>
        private void TakeCommitSignatures(JObject SignaturesJSON)
        {

            if (!RoamingNetworkCommitSignature.TryParseCommitSignatures(SignaturesJSON, out var commitId, out var signatures, out var changeSetSignatures, out var errorResponse))
            {
                RaiseError("Invalid commit signatures: " + errorResponse, null);
                return;
            }

            var currentHistory = History!;

            if (currentHistory.Contains(commitId) &&
                !Taking(() => currentHistory.TryAddChangeSetSignatures(commitId, changeSetSignatures, options.VerifyChangeSetSignature, out _, out _, out errorResponse) &&
                              currentHistory.TryAddSignatures         (commitId, signatures,          options.VerifyCommitSignature, out _, out _, out errorResponse)))
            {
                RaiseError("The commit signatures of the leader can not be taken: " + errorResponse, null);
            }

        }

        #endregion

        #region (private) TakeStatusUpdate(StatusJSON)

        private void TakeStatusUpdate(JObject StatusJSON)
        {

            if (POIStatusUpdate.TryParse(StatusJSON, out var statusUpdate, out var errorResponse))
            {
                // First: taking it tells of it, and what came from there does not go back.
                Received(statusUpdate);
                History!.RuntimeStatus.TryUpdate(statusUpdate, out _);
            }

            else
                RaiseError("Invalid status update: " + errorResponse, null);

        }

        #endregion

        #region (private) Received(StatusUpdate)

        /// <summary>
        /// Remember the given status update as known at the other server, unless a later one of the entity is.
        /// </summary>
        private void Received(POIStatusUpdate StatusUpdate)
        {

            var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(StatusUpdate.Timestamp.ToUnixTimeMilliseconds());

            receivedStatus.AddOrUpdate((StatusUpdate.Kind, StatusUpdate.EntityType, StatusUpdate.EntityId),
                                       (timestamp, StatusUpdate.Value),
                                       (_, known) => timestamp >= known.Timestamp ? (timestamp, StatusUpdate.Value) : known);

        }

        #endregion

        #region (private) IsReceived(StatusUpdate)

        /// <summary>
        /// Whether the other server knows the given status of the entity already, e.g. as it came from there.
        /// </summary>
        private Boolean IsReceived(POIStatusUpdate StatusUpdate)

            => receivedStatus.TryGetValue((StatusUpdate.Kind, StatusUpdate.EntityType, StatusUpdate.EntityId), out var known) &&
               known.Timestamp.ToUnixTimeMilliseconds() == StatusUpdate.Timestamp.ToUnixTimeMilliseconds() &&
               String.Equals(known.Value, StatusUpdate.Value, StringComparison.OrdinalIgnoreCase);

        #endregion

        #region (private) Watch(History)

        /// <summary>
        /// Push the new commits and status updates of the given history from now on, none of the one before; called with watchLock held.
        /// </summary>
        private void Watch(RoamingNetworkHistory? History)
        {

            if (watched is not null)
            {
                watched.OnCommitAnnouncement          -= Announced;
                watched.OnCommitSignatures            -= CommitSignaturesAdded;
                watched.RuntimeStatus.OnStatusUpdate  -= StatusUpdated;
                watched.OnPriceStatement              -= PriceStatementTaken;
                watched.OnStatusStatement             -= StatusStatementTaken;
                watched.OnAttestation                 -= AttestationTaken;
                WatchCheckpoints(watched, false);
                WatchCoSigning  (watched, false);
            }

            watched = outgoing is not null ? History : null;

            if (watched is not null)
            {

                if (options.PushCommits)
                {
                    watched.OnCommitAnnouncement          += Announced;
                    watched.OnCommitSignatures            += CommitSignaturesAdded;
                }

                if (options.PushStatus)
                    watched.RuntimeStatus.OnStatusUpdate  += StatusUpdated;

                if (options.PushPriceStatements)
                    watched.OnPriceStatement              += PriceStatementTaken;

                if (options.PushStatusStatements)
                    watched.OnStatusStatement             += StatusStatementTaken;

                if (options.PushAttestations)
                    watched.OnAttestation                 += AttestationTaken;

                WatchCheckpoints(watched, true);
                WatchCoSigning  (watched, true);

            }

        }

        private void Announced(RoamingNetworkCommitAnnouncement Announcement)
        {
            if (!receivedCommits.ContainsKey(Announcement.CommitId))
                Volatile.Read(ref outgoing)?.Writer.TryWrite(Announcement.Commit);
        }

        // New signatures of a commit, e.g. of a signer here or taken from a third server, go to the other server with
        // the commit, which takes those it lacks; not those taken from there.
        private void CommitSignaturesAdded(RoamingNetworkCommit                          Commit,
                                           IReadOnlyList<RoamingNetworkCommitSignature>  NewSignatures)
        {
            if (!ReferenceEquals(taking, this))
                Volatile.Read(ref outgoing)?.Writer.TryWrite(Commit);
        }

        private void StatusUpdated(POIStatusUpdate StatusUpdate)
        {
            if (Volatile.Read(ref outgoing) is Channel<Object> pushes)
                QueueStatus(StatusUpdate, pushes.Writer);
        }

        #endregion

        #region (private) QueueStatus(StatusUpdate, Pushes)

        /// <summary>
        /// Queue the given status update to be pushed, unless the other server knows it or it is queued already.
        /// Pushed twice, a refused one was refused twice, and "refused 2 of 4" told of two refusals of one.
        /// </summary>
        private void QueueStatus(POIStatusUpdate        StatusUpdate,
                                 ChannelWriter<Object>  Pushes)
        {

            lock (queueLock)
            {

                var key = (StatusUpdate.Kind, StatusUpdate.EntityType, StatusUpdate.EntityId);

                if (IsReceived(StatusUpdate) ||
                    queuedStatus.TryGetValue(key, out var queued) &&
                    queued.Timestamp == StatusUpdate.Timestamp.ToUnixTimeMilliseconds() &&
                    String.Equals(queued.Value, StatusUpdate.Value, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                queuedStatus[key] = (StatusUpdate.Timestamp.ToUnixTimeMilliseconds(), StatusUpdate.Value);
                Pushes.TryWrite(StatusUpdate);

            }

        }

        #endregion

        #region (private) CatchUpAsync(Connection, CancellationToken)

        /// <summary>
        /// Append all commits of the other server missing here, page by page, naming the commits held here,
        /// until there are no more. None of them known there makes the peer start again from a checkpoint
        /// proven to follow them; without one, it refuses and keeps its history.
        /// </summary>
        private async Task CatchUpAsync(Connection         Connection,
                                        CancellationToken  CancellationToken)
        {

            while (true)
            {

                var currentHistory  = History!;
                var answer          = await Connection.RequestAsync("commits",
                                                                    new JObject(
                                                                        new JProperty(POI_API.PropertyKeys.Have,  new JArray(currentHistory.HaveIds().Select(commitId => commitId.ToString()))),
                                                                        new JProperty(POI_API.PropertyKeys.Max,   options.MaxCommitsPerRequest)
                                                                    ),
                                                                    CancellationToken);

                if (answer.IsError)
                {

                    if (answer.ErrorCode == POIWebSocketErrorCodes.NotFound)
                    {
                        await StartFromSnapshotAsync(Connection, Replacement.Unknown, CancellationToken);
                        continue;
                    }

                    throw new POIWebSocketRequestException("commits", answer);

                }

                var commits = new List<RoamingNetworkCommit>();

                foreach (var commitJSON in answer.GetPayloadJSON()?[POI_API.PropertyKeys.Commits]?.OfType<JObject>() ?? [])
                {

                    if (!RoamingNetworkCommit.TryParse(commitJSON, out var commit, out var commitError, options.ChangeSetLimits))
                        throw new InvalidOperationException("Invalid commit of the other server: " + commitError);

                    receivedCommits.TryAdd(commit.Id, 0);
                    commits.Add(commit);

                }

                // Until a page brings nothing new: the other server may send fewer than asked for, and some held here already.
                if (commits.All(commit => currentHistory.Contains(commit.Id)))
                    return;

                String? appendError = null;

                if (!Taking(() => currentHistory.TryAppend(commits, out _, out appendError, options.VerifyChangeSetSignature, options.VerifyCommitSignature, options.RequiredSignatureRoles)))
                    throw new InvalidOperationException("The commits of the other server can not be appended: " + appendError);

            }

        }

        #endregion

        #region (private) StartFromSnapshotAsync(Connection, Reason, CancellationToken)

        /// <summary>
        /// Start a history anew, anchored in the trust anchor (SPECIFICATION.md, section 10.5): from the version of the
        /// latest checkpoint of the other server carrying the signatures required and signed as the trust anchor requires,
        /// when the peer joins from checkpoints, from a snapshot of its head attested so otherwise. The commits since come
        /// with catching up. The history held here, if any, is replaced only as the reason allows: by one of no epoch before,
        /// in the next epoch only by one of a later epoch, and, as the other server knows none of its commits, only by one
        /// proven to follow its head and its tips. Else the peer refuses: it keeps its history with its commits not pushed
        /// yet, tells why (OnHistoryReplacementRefused), and asks again after waiting, as after every failure.
        /// </summary>
        private async Task StartFromSnapshotAsync(Connection         Connection,
                                                  Replacement        Reason,
                                                  CancellationToken  CancellationToken)
        {

            var currentHistory  = Reason == Replacement.Start ? null : History;

            // Fail closed: no history of the other server without the trust anchor of the roaming network.
            if ((followedTrustAnchor ?? options.TrustAnchor) is not RoamingNetworkTrustAnchor trustAnchor)
                throw Refused(currentHistory, "Without the trust anchor of the roaming network (RoamingNetworkPeerOptions.TrustAnchor) the peer starts no history from the other server!");

            // The keys of its operator may be others by now than the trust anchor names: led there by its key statements.
            trustAnchor = await FollowKeyStatementsAsync(Connection, trustAnchor, CancellationToken);

            var (newHistory, checkpoint)  = await TryJoinFromCheckpointAsync(Connection, trustAnchor, CancellationToken);
            var statusSnapshot            = false;

            if (newHistory is null)
            {

                var snapshot = await Expect(Connection,
                                            "snapshot",
                                            new JObject(new JProperty(POI_API.PropertyKeys.RuntimeStatus, options.FollowStatus)),
                                            CancellationToken);

                // Its head as the roaming network operator attested it: the keys of the operator it names are public.
                if (!RoamingNetworkHistory.TryFromAnchoredSnapshot(snapshot, trustAnchor, out newHistory, out var anchorError, Limits: options.ChangeSetLimits))
                    throw Refused(currentHistory, $"The snapshot of the other server is not anchored in the trust anchor of the roaming network '{trustAnchor.Id}': {anchorError}");

                statusSnapshot = options.FollowStatus;

            }

            // Its head commit in the only version there is: the one of the snapshot, or of the checkpoint, it leads to.
            if (!RoamingNetworkHistory.CheckSignatures(newHistory.Head.Commit, newHistory.Head.RoamingNetwork, options.VerifyCommitSignature, options.RequiredSignatureRoles, out var signatureError))
                throw Refused(currentHistory, "The snapshot of the other server is not signed as required: " + signatureError);

            if (currentHistory is not null)
            {

                // Never back to an epoch before; into the next one only forward.
                if (newHistory.Epoch.Number < currentHistory.Epoch.Number ||
                   (Reason == Replacement.NextEpoch && newHistory.Epoch.Number == currentHistory.Epoch.Number))
                {
                    throw Refused(currentHistory, $"The other server gives a history of the epoch {newHistory.Epoch.Number}, this one is of the epoch {currentHistory.Epoch.Number}!");
                }

                // Of the same epoch, unknown there: only one following everything held here.
                if (Reason == Replacement.Unknown &&
                    newHistory.Epoch.Number == currentHistory.Epoch.Number &&
                    await WhyNotFollowingAsync(Connection, currentHistory, newHistory, checkpoint, CancellationToken) is String notFollowing)
                {
                    throw Refused(currentHistory, notFollowing);
                }

            }

            if (options.Retention is not null)
                newHistory.Retention = options.Retention;

            // The store, of the history replaced or given, keeps the new one from now on; one of another epoch a store of its own.
            var store = History is not null && History.Epoch.Number != newHistory.Epoch.Number
                            ? options.EpochStore?.Invoke(newHistory.Epoch.Number)
                            : History?.DetachStore() ?? options.Store;

            if (store is not null)
                newHistory.AttachStore(store);

            // So does the archive: the segments of the history replaced stay where they are.
            newHistory.Archive = History?.Archive ?? options.Archive;

            // The status of the snapshot is the one there.
            receivedStatus.Clear();

            foreach (var statusUpdate in newHistory.RuntimeStatus.All)
                Received(statusUpdate);

            RoamingNetworkHistory? oldHistory;

            lock (watchLock)
            {
                oldHistory = Interlocked.Exchange(ref history, newHistory);
                Watch(newHistory);
            }

            statusFromSnapshot = statusSnapshot;

            try
            {
                OnHistoryReplaced?.Invoke(this, oldHistory, newHistory);
            }
            finally
            {
                // A reset asked for is done, once it was told: who waits for it sees the history replaced.
                if (Reason is Replacement.Start or Replacement.Reset)
                    Interlocked.Exchange(ref reset, null)?.TrySetResult();
            }

        }

        #endregion

        #region (private) FollowKeyStatementsAsync(Connection, TrustAnchor, CancellationToken)

        /// <summary>
        /// The trust anchor the key statements of the other server lead to from the given one, where the options say
        /// how they are followed (RoamingNetworkPeerOptions.FollowKeyStatements); the given one otherwise, also where
        /// the other server gives none or they lead nowhere: what is anchored in it then is taken or refused as before.
        /// </summary>
        private async Task<RoamingNetworkTrustAnchor> FollowKeyStatementsAsync(Connection                 Connection,
                                                                               RoamingNetworkTrustAnchor  TrustAnchor,
                                                                               CancellationToken          CancellationToken)
        {

            if (options.FollowKeyStatements is null)
                return TrustAnchor;

            JObject answer;

            try
            {
                answer = await Expect(Connection, "keyStatements", [], CancellationToken);
            }
            catch (POIWebSocketRequestException)
            {
                // A server that does not give them.
                return TrustAnchor;
            }

            var statements = new List<RoamingNetworkKeyStatement>();

            foreach (var json in (answer[POI_API.PropertyKeys.KeyStatements] as JArray)?.OfType<JObject>() ?? [])
            {

                // One that can not be read ends what leads on from the ones before it.
                if (!RoamingNetworkKeyStatement.TryParse(json, out var statement, out _))
                    return TrustAnchor;

                statements.Add(statement);

            }

            if (statements.Count == 0)
                return TrustAnchor;

            if (options.FollowKeyStatements(statements) is not RoamingNetworkTrustAnchor followed || followed.Id != TrustAnchor.Id)
                return TrustAnchor;

            followedTrustAnchor = followed;

            return followed;

        }

        #endregion

        #region (private) Refused(History, Reason)

        /// <summary>
        /// The error of a history of the other server not taken: the history held here, if any, stays, and is told of
        /// (OnHistoryReplacementRefused). Thrown, it ends the connection, and the peer asks again after waiting.
        /// </summary>
        private InvalidOperationException Refused(RoamingNetworkHistory?  History,
                                                  String                  Reason)
        {

            if (History is not null)
            {
                try
                {
                    OnHistoryReplacementRefused?.Invoke(this, History, Reason);
                }
                catch
                { }
            }

            return new InvalidOperationException(Reason);

        }

        #endregion

        #region (private static) HaveIdsAsync(Connection, Required, CancellationToken)

        /// <summary>
        /// The commits the other server names as held there: its tips, its latest commits, older ones at growing
        /// distances, and its root, in this order (RoamingNetworkHistory.HaveIds).
        /// Not required, a server not telling them names none.
        /// </summary>
        /// <param name="Connection">The connection to the other server.</param>
        /// <param name="Required">Whether a server not telling them fails the synchronization.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        private static async Task<RoamingNetworkCommit_Id[]> HaveIdsAsync(Connection         Connection,
                                                                          Boolean            Required,
                                                                          CancellationToken  CancellationToken)
        {

            var answer = await Connection.RequestAsync("haveIds", [], CancellationToken);

            if (answer.IsError)
                return Required
                           ? throw new POIWebSocketRequestException("haveIds", answer)
                           : [];

            var haveIds = answer.GetPayloadJSON() ?? [];

            // As many as a server takes: naming fewer of them held there only pushes some again, which changes nothing.
            return (haveIds[POI_API.PropertyKeys.HaveIds] as JArray ?? []).
                       Take   (RoamingNetworkHistory.DefaultMaxHaveIds).
                       Select (item     => RoamingNetworkCommit_Id.TryParse(item.Value<String>() ?? "", out var commitId) ? commitId : (RoamingNetworkCommit_Id?) null).
                       Where  (commitId => commitId.HasValue).
                       Select (commitId => commitId!.Value).
                       Distinct().
                       ToArray();

        }

        #endregion

        #region (private) PushMissingCommitsAsync(Connection, Have, CancellationToken)

        /// <summary>
        /// Push the commits of this history the other server misses, as it names the commits it holds, page by page.
        /// A server not allowing it is told so once, by an error.
        /// </summary>
        /// <param name="Connection">The connection to the other server.</param>
        /// <param name="Have">The commits the other server names as held there.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        private async Task PushMissingCommitsAsync(Connection                         Connection,
                                                   IReadOnlyList<RoamingNetworkCommit_Id>  Have,
                                                   CancellationToken                  CancellationToken)
        {

            var currentHistory = History!;

            if (!currentHistory.TryGetMissingCommits(Have, out var missing, out _, Int32.MaxValue))
                return;

            foreach (var page in missing.Where(commit => !receivedCommits.ContainsKey(commit.Id)).Chunk(options.MaxCommitsPerRequest))
                if (!await TryPushAsync(Connection, page, CancellationToken))
                    return;

        }

        #endregion

        #region (private) ExchangeCommitSignaturesAsync(Connection, Have, CancellationToken)

        /// <summary>
        /// Take the signatures of the latest commits held at both servers that this history lacks, and push those commits
        /// whose signatures the other server lacks. A change set committed at both at the same time, or a commit signed at
        /// one while they were apart, carries some of the signatures on each side, and the commit is held at both, so
        /// catching up and pushing the missing commits bring none of them. The commits looked at are the latest the other
        /// server names, its tips first, and the latest held here it names, at most ExchangeSignaturesOfLatestCommits of
        /// each; each is asked for alone ("commit").
        /// </summary>
        /// <param name="Connection">The connection to the other server.</param>
        /// <param name="Have">The commits the other server names as held there.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        private async Task ExchangeCommitSignaturesAsync(Connection                              Connection,
                                                         IReadOnlyList<RoamingNetworkCommit_Id>  Have,
                                                         CancellationToken                       CancellationToken)
        {

            var currentHistory  = History!;
            var heldThere       = Have.ToHashSet();
            var latest          = Have.Take(options.ExchangeSignaturesOfLatestCommits).
                                      Concat(currentHistory.HaveIds(options.ExchangeSignaturesOfLatestCommits).Where(heldThere.Contains)).
                                      Distinct().
                                      ToArray();

            var push            = new List<RoamingNetworkCommit>();

            foreach (var commitId in latest)
            {

                if (!currentHistory.TryGetCommit(commitId, out var held))
                    continue;

                var answer = await Connection.RequestAsync("commit",
                                                           new JObject(new JProperty(RoamingNetworkCommitSignature.PropertyKeys.CommitId, commitId.ToString())),
                                                           CancellationToken);

                // Not held there after all, e.g. compacted meanwhile, or a server not telling: nothing to exchange.
                if (answer.IsError ||
                    answer.GetPayloadJSON() is not JObject commitJSON ||
                    !RoamingNetworkCommit.TryParse(commitJSON, out var there, out _, options.ChangeSetLimits) ||
                    there.Id != commitId)
                {
                    continue;
                }

                // The signatures of its change set first, which those of the commit name (SPECIFICATION.md, section 5.4).
                if (HasSignaturesLackingIn(there, held) &&
                    !Taking(() => currentHistory.TryAddChangeSetSignatures(commitId, there.ChangeSet?.Signatures ?? [], options.VerifyChangeSetSignature, out _, out _, out var changeSetSignaturesError) &&
                                  currentHistory.TryAddSignatures         (commitId, there.Signatures,                   options.VerifyCommitSignature,    out held, out _, out changeSetSignaturesError)
                                      || Refused(changeSetSignaturesError)))
                {
                    continue;
                }

                if (HasSignaturesLackingIn(held!, there))
                    push.Add(held!);

            }

            if (options.PushCommits)
                foreach (var page in push.Chunk(options.MaxCommitsPerRequest))
                    if (!await TryPushAsync(Connection, page, CancellationToken))
                        return;

            Boolean Refused(String? ErrorResponse)
            {
                RaiseError("The commit signatures of the other server can not be taken: " + ErrorResponse, null);
                return false;
            }

        }

        #endregion

        #region (private static) HasSignaturesLackingIn(Commit, Other)

        /// <summary>
        /// Whether the given commit has signatures the other one of it lacks: of a key in a role it has none of, or of its
        /// change set by a key it has none of (SPECIFICATION.md, section 5.4).
        /// </summary>
        private static Boolean HasSignaturesLackingIn(RoamingNetworkCommit  Commit,
                                                      RoamingNetworkCommit  Other)

            => RoamingNetworkCommitSignature.NotYetIn(Other.Signatures, Commit.Signatures).Length > 0 ||
               (Commit.ChangeSet?.Signatures ?? []).Any(signature => !(Other.ChangeSet?.Signatures ?? []).Any(otherSignature => otherSignature.KeyId == signature.KeyId));

        #endregion

        #region (private) Taking(Take)

        /// <summary>
        /// Take what the other server sent, as this peer: the signatures added by it are not pushed back there.
        /// </summary>
        private Boolean Taking(Func<Boolean> Take)
        {

            var before = taking;
            taking = this;

            try
            {
                return Take();
            }
            finally
            {
                taking = before;
            }

        }

        #endregion

        #region (private) PushAsync(Connection, Pushes, CancellationToken)

        /// <summary>
        /// Push the new commits, status updates, checkpoints and price statements of this history to the other server, as they come, in their order,
        /// e.g. a new EVSE before its status; those of a kind waiting together at once.
        /// A kind the other server does not take is not pushed any more.
        /// </summary>
        private async Task PushAsync(Connection             Connection,
                                     ChannelReader<Object>  Pushes,
                                     CancellationToken      CancellationToken)
        {

            var pushCommits               = options.PushCommits;
            var pushStatus                = options.PushStatus;
            var pushCheckpoints           = options.PushCheckpoints;
            var pushPriceStatements       = options.PushPriceStatements;
            var pushStatusStatements      = options.PushStatusStatements;
            var pushPendingChangeSets     = options.PushPendingChangeSets;
            var pushPendingKeyStatements  = options.PushPendingKeyStatements;
            var pushAttestations          = options.PushAttestations;
            Object? next                  = null;

            while (pushCommits || pushStatus || pushCheckpoints || pushPriceStatements || pushStatusStatements || pushPendingChangeSets || pushPendingKeyStatements || pushAttestations)
            {

                if (next is null)
                {

                    if (!await Pushes.WaitToReadAsync(CancellationToken))
                        return;

                    if (!Pushes.TryRead(out next))
                        continue;

                }

                if (next is RoamingNetworkCommit firstCommit)
                {

                    var commits = new List<RoamingNetworkCommit> { firstCommit };
                    next = null;

                    while (commits.Count < options.MaxCommitsPerRequest && Pushes.TryRead(out next) && next is RoamingNetworkCommit commit)
                    {
                        commits.Add(commit);
                        next = null;
                    }

                    if (pushCommits && !await TryPushAsync(Connection, commits, CancellationToken))
                        pushCommits = false;

                }

                else if (next is POIStatusUpdate firstStatusUpdate)
                {

                    var statusUpdates = new List<POIStatusUpdate> { firstStatusUpdate };
                    next = null;

                    while (statusUpdates.Count < options.MaxStatusUpdatesPerRequest && Pushes.TryRead(out next) && next is POIStatusUpdate statusUpdate)
                    {
                        statusUpdates.Add(statusUpdate);
                        next = null;
                    }

                    if (pushStatus && !await TryPushStatusAsync(Connection, statusUpdates, CancellationToken))
                        pushStatus = false;

                }

                else if (next is RoamingNetworkPriceStatement firstPriceStatement)
                {

                    var priceStatements = new List<RoamingNetworkPriceStatement> { firstPriceStatement };
                    next = null;

                    while (priceStatements.Count < options.MaxStatusUpdatesPerRequest && Pushes.TryRead(out next) && next is RoamingNetworkPriceStatement priceStatement)
                    {
                        priceStatements.Add(priceStatement);
                        next = null;
                    }

                    if (pushPriceStatements && !await TryPushPriceStatementsAsync(Connection, priceStatements, CancellationToken))
                        pushPriceStatements = false;

                }

                else if (next is RoamingNetworkStatusStatement firstStatusStatement)
                {

                    var statusStatements = new List<RoamingNetworkStatusStatement> { firstStatusStatement };
                    next = null;

                    while (statusStatements.Count < options.MaxStatusUpdatesPerRequest && Pushes.TryRead(out next) && next is RoamingNetworkStatusStatement statusStatement)
                    {
                        statusStatements.Add(statusStatement);
                        next = null;
                    }

                    if (pushStatusStatements && !await TryPushStatusStatementsAsync(Connection, statusStatements, CancellationToken))
                        pushStatusStatements = false;

                }

                else if (next is RoamingNetworkCheckpoint checkpoint)
                {

                    next = null;

                    if (pushCheckpoints && !await TryPushCheckpointsAsync(Connection, [ checkpoint ], CancellationToken))
                        pushCheckpoints = false;

                }

                else if (next is CheckpointSignaturesPush checkpointSignatures)
                {

                    next = null;

                    if (pushCheckpoints && !await TryPushCheckpointSignaturesAsync(Connection, checkpointSignatures, CancellationToken))
                        pushCheckpoints = false;

                }

                else if (next is PendingChangeSetPush pendingChangeSet)
                {

                    next = null;

                    if (pushPendingChangeSets && !await TryPushPendingChangeSetAsync(Connection, pendingChangeSet, CancellationToken))
                        pushPendingChangeSets = false;

                }

                else if (next is PendingChangeSetWithdrawalPush pendingWithdrawal)
                {

                    next = null;

                    if (pushPendingChangeSets && !await TryPushPendingWithdrawalAsync(Connection, pendingWithdrawal, CancellationToken))
                        pushPendingChangeSets = false;

                }

                else if (next is PendingKeyStatementPush pendingKeyStatement)
                {

                    next = null;

                    if (pushPendingKeyStatements && !await TryPushPendingKeyStatementAsync(Connection, pendingKeyStatement, CancellationToken))
                        pushPendingKeyStatements = false;

                }

                else if (next is RoamingNetworkAttestation firstAttestation)
                {

                    var attestations = new List<RoamingNetworkAttestation> { firstAttestation };
                    next = null;

                    while (attestations.Count < options.MaxStatusUpdatesPerRequest && Pushes.TryRead(out next) && next is RoamingNetworkAttestation attestation)
                    {
                        attestations.Add(attestation);
                        next = null;
                    }

                    if (pushAttestations && !await TryPushAttestationsAsync(Connection, attestations, CancellationToken))
                        pushAttestations = false;

                }

                else
                    next = null;

            }

        }

        #endregion

        #region (private) TryPushStatusAsync(Connection, StatusUpdates, CancellationToken)

        /// <summary>
        /// Push the given status updates; false when the other server does not allow it.
        /// </summary>
        private async Task<Boolean> TryPushStatusAsync(Connection                      Connection,
                                                       IReadOnlyList<POIStatusUpdate>  StatusUpdates,
                                                       CancellationToken               CancellationToken)
        {

            var answer = await Connection.RequestAsync("pushStatusUpdates",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.StatusUpdates, new JArray(StatusUpdates.Select(statusUpdate => statusUpdate.ToJSON(Embedded: true))))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server takes no status updates: {answer.ErrorDescription}", null);
                return false;
            }

            var refused = (answer.GetPayloadJSON()?[POI_API.PropertyKeys.Results] as JArray ?? []).
                              OfType<JObject>().
                              Where (result => result[POI_API.PropertyKeys.Result]?.Value<String>() == nameof(POIStatusUpdateResult.Refused)).
                              ToArray();

            if (refused.Length > 0)
                RaiseError($"The other server refused {refused.Length} of {StatusUpdates.Count} status updates: {refused[0][POI_API.PropertyKeys.Description]?.Value<String>()}", null);

            return true;

        }

        #endregion

        #region (private) TryPushAsync(Connection, Commits, CancellationToken)

        /// <summary>
        /// Push the given commits; false when the other server does not allow it.
        /// </summary>
        private async Task<Boolean> TryPushAsync(Connection                           Connection,
                                                 IReadOnlyList<RoamingNetworkCommit>  Commits,
                                                 CancellationToken                    CancellationToken)
        {

            if (Commits.Count == 0)
                return true;

            var answer = await Connection.RequestAsync("pushCommits",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.Commits, new JArray(Commits.Select(commit => commit.ToJSON(Embedded: true))))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server takes no commits: {answer.ErrorDescription}", null);
                return false;
            }

            if (answer.GetPayloadJSON()?[POI_API.PropertyKeys.Description]?.Value<String>() is String description)
                RaiseError("The other server did not take all commits: " + description, null);

            return true;

        }

        #endregion

        #region (private static) Expect(Connection, Action, Payload, CancellationToken)

        /// <summary>
        /// The payload of the response, or a POIWebSocketRequestException.
        /// </summary>
        private static async Task<JObject> Expect(Connection         Connection,
                                                  String             Action,
                                                  JObject            Payload,
                                                  CancellationToken  CancellationToken)
        {

            var answer = await Connection.RequestAsync(Action, Payload, CancellationToken);

            return answer.IsError
                       ? throw new POIWebSocketRequestException(Action, answer)
                       : answer.GetPayloadJSON() ?? [];

        }

        #endregion

        #region (private) RaiseError(Description, Exception)

        private void RaiseError(String      Description,
                                Exception?  Exception)
        {
            try
            {
                OnError?.Invoke(this, Description, Exception);
            }
            catch
            { }
        }

        private void NotifyFurtherTopic(String?  Action,
                                        JObject  Payload)
        {
            if (Action is null)
                return;

            try
            {
                OnNotice?.Invoke(this, Action, Payload);
            }
            catch (Exception e)
            {
                RaiseError($"A push '{Action}' of the other server could not be taken: {e.Message}", e);
            }
        }

        #endregion


        #region (private class) Connection

        /// <summary>
        /// One WebSocket connection to the leader: requests matched to their answers, pushes in their order.
        /// </summary>
        private sealed class Connection : IAsyncDisposable
        {

            #region Data

            private readonly RoamingNetworkPeer                                                   follower;
            private readonly ClientWebSocket                                                          webSocket    = new ();
            private readonly SemaphoreSlim                                                            sendLock     = new (1, 1);
            private readonly ConcurrentDictionary<String, TaskCompletionSource<POIWebSocketMessage>>  pending      = new (StringComparer.Ordinal);
            private readonly CancellationTokenSource                                                  closed       = new ();
            private          Task?                                                                    receiver;
            private          Int64                                                                    messageCounter;

            #endregion

            #region Properties

            /// <summary>
            /// The pushes of the leader, in their order; completed when the connection ends.
            /// </summary>
            public Channel<POIWebSocketMessage>  Pushes  { get; } = Channel.CreateUnbounded<POIWebSocketMessage>(new UnboundedChannelOptions { SingleReader = true });

            public Boolean                       IsOpen
                => webSocket.State == WebSocketState.Open && !closed.IsCancellationRequested;

            #endregion

            private Connection(RoamingNetworkPeer Follower)
            {
                this.follower = Follower;
            }

            #region (static) ConnectAsync(Follower, CancellationToken)

            public static async Task<Connection> ConnectAsync(RoamingNetworkPeer  Follower,
                                                              CancellationToken       CancellationToken)
            {

                var connection = new Connection(Follower);

                try
                {

                    // Revocation asked, unless the caller judges the other server itself.
                    connection.webSocket.Options.RemoteCertificateValidationCallback = ServerCertificateRevocation.Validate;

                    Follower.options.ConfigureWebSocket?.Invoke(connection.webSocket.Options);

                    await connection.webSocket.ConnectAsync(Follower.PeerURL, CancellationToken);

                    connection.receiver = Task.Run(connection.ReceiveAsync);

                    return connection;

                }
                catch
                {
                    await connection.DisposeAsync();
                    throw;
                }

            }

            #endregion

            #region RequestAsync(Action, Payload, CancellationToken)

            /// <summary>
            /// Send a request and wait for its response or request error.
            /// </summary>
            public async Task<POIWebSocketMessage> RequestAsync(String             Action,
                                                                JObject            Payload,
                                                                CancellationToken  CancellationToken)
            {

                var messageId  = "f" + Interlocked.Increment(ref messageCounter);
                var answer     = new TaskCompletionSource<POIWebSocketMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

                pending[messageId] = answer;

                try
                {

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken, closed.Token);

                    await sendLock.WaitAsync(linked.Token);

                    try
                    {
                        await webSocket.SendAsync(Encoding.UTF8.GetBytes(POIWebSocketMessage.Request(messageId, Action, Payload).ToJSONText()),
                                                  WebSocketMessageType.Text,
                                                  true,
                                                  linked.Token);
                    }
                    finally
                    {
                        sendLock.Release();
                    }

                    return await answer.Task.WaitAsync(follower.options.RequestTimeout, linked.Token);

                }
                catch (OperationCanceledException) when (closed.IsCancellationRequested && !CancellationToken.IsCancellationRequested)
                {
                    throw new WebSocketException($"The connection closed before the request '{Action}' was answered!");
                }
                finally
                {
                    pending.TryRemove(messageId, out _);
                }

            }

            #endregion

            #region (private) ReceiveAsync()

            /// <summary>
            /// Read the messages of the leader until the connection ends: answers to their requests, pushes into the channel.
            /// </summary>
            private async Task ReceiveAsync()
            {

                var buffer = new Byte[64 * 1024];

                try
                {

                    while (webSocket.State == WebSocketState.Open)
                    {

                        using var message = new MemoryStream();
                        WebSocketReceiveResult result;

                        do
                        {

                            result = await webSocket.ReceiveAsync(buffer, closed.Token);

                            if (message.Length + result.Count > follower.options.MaxMessageBytes)
                            {
                                await webSocket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "Too large", CancellationToken.None);
                                return;
                            }

                            message.Write(buffer, 0, result.Count);

                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            try
                            {
                                await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                            }
                            catch
                            { }
                            return;
                        }

                        POIWebSocketMessage? received = null;

                        var parsed = result.MessageType == WebSocketMessageType.Binary
                                         ? POIWebSocketMessage.TryParse(message.ToArray(), out received, out _)
                                         : POIJSON.TryUTF8Text(message.ToArray(), out var text, out _) &&
                                           POIWebSocketMessage.TryParse(text, out received, out _);

                        if (!parsed)
                            continue;

                        if (received!.MessageType == POIWebSocketMessageType.Send)
                            Pushes.Writer.TryWrite(received);

                        else if (pending.TryRemove(received.MessageId, out var answer))
                            answer.TrySetResult(received);

                    }

                }
                catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
                { }
                finally
                {
                    Pushes.Writer.TryComplete();
                    closed.Cancel();
                }

            }

            #endregion

            #region Abort()

            /// <summary>
            /// End the connection at once, e.g. for a reset: what waits for an answer fails, and the pushes end.
            /// </summary>
            public void Abort()
            {
                try
                {
                    closed.Cancel();
                    webSocket.Abort();
                }
                catch (ObjectDisposedException)
                { }
            }

            #endregion

            #region DisposeAsync()

            public async ValueTask DisposeAsync()
            {

                // Only the close frame: the receiver is still reading, and a socket reads in one place at a time.
                if (webSocket.State == WebSocketState.Open)
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                    }
                    catch
                    { }
                }

                closed.Cancel();
                webSocket.Abort();

                if (receiver is not null)
                {
                    try
                    {
                        await receiver;
                    }
                    catch
                    { }
                }

                webSocket.Dispose();

            }

            #endregion

        }

        #endregion

    }

}

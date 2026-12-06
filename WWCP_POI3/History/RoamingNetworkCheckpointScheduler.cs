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

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Options for <see cref="RoamingNetworkCheckpointScheduler"/> (SPECIFICATION.md, sections 8.5, 10.2, 10.3 and 10.6).
    /// </summary>
    public sealed class RoamingNetworkCheckpointSchedulerOptions
    {

        /// <summary>
        /// Whether this server proposes new checkpoints when <see cref="CheckpointInterval"/> elapsed and there are new
        /// commits since the latest checkpoint. Default: true.
        /// </summary>
        public Boolean        MakeCheckpoints                          { get; init; } = true;

        /// <summary>
        /// Minimum interval between checkpoints proposed here; 1 hour by default (SPECIFICATION.md, section 10.3).
        /// </summary>
        public TimeSpan       CheckpointInterval                       { get; init; } = TimeSpan.FromHours(1);

        /// <summary>
        /// Whether to automatically co-sign checkpoints received from peer RNO hubs with this history's
        /// <see cref="RoamingNetworkHistory.CheckpointSigners"/> so checkpoints reach RNO quorum across hubs. Default: true.
        /// </summary>
        public Boolean        CoSignPeerCheckpoints                    { get; init; } = true;

        /// <summary>
        /// Whether to refresh the short-lived root attestations of the head on every tick so 15-minute attestations stay
        /// valid without new commits. Default: true.
        /// </summary>
        public Boolean        RefreshAttestations                      { get; init; } = true;

        /// <summary>
        /// Whether to compact the history automatically once a checkpoint carries the RNO quorum and the signatures of at
        /// least <see cref="RequiredWitnessSignaturesForCompaction"/> trusted witness organizations. Default: true.
        /// </summary>
        public Boolean        AutoCompact                              { get; init; } = true;

        /// <summary>
        /// Minimum number of trusted witness organizations whose valid signatures a checkpoint carries before automatic
        /// compaction runs; 0 by default. Only <see cref="TrustedWitnesses"/> count, each signature verified under the key
        /// trusted for its witness, and the witnesses of one organization count once (<see cref="WitnessOrganizations"/>),
        /// as for an emergency epoch recovery (SPECIFICATION.md, section 14.14): compaction drops commits for good.
        /// </summary>
        public Int32          RequiredWitnessSignaturesForCompaction   { get; init; } = 0;

        /// <summary>
        /// The witnesses this server trusts for <see cref="RequiredWitnessSignaturesForCompaction"/>, each with the key
        /// trusted for it, as a verifier configures them: a witness signature counts only where its signer is one of them
        /// and it verifies under that key, valid at its signedAt. None by default: then no checkpoint has the witness
        /// signatures asked for, and nothing is compacted automatically while any are.
        /// </summary>
        public IReadOnlyList<TrustedWitness>  TrustedWitnesses         { get; init; } = [];

        /// <summary>
        /// The organization of each of the <see cref="TrustedWitnesses"/>, by the name of the witness: the witnesses of one
        /// organization count once. A witness not named here counts as an organization of its own.
        /// </summary>
        public IReadOnlyDictionary<String, String>?  WitnessOrganizations  { get; init; }

        /// <summary>
        /// Background polling interval when started via <see cref="RoamingNetworkCheckpointScheduler.Start"/>; 1 minute by default.
        /// </summary>
        public TimeSpan       PollInterval                             { get; init; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Time provider used for background ticks; <see cref="TimeProvider.System"/> by default.
        /// </summary>
        public TimeProvider?  TimeProvider                             { get; init; }

    }


    /// <summary>
    /// Summary of one <see cref="RoamingNetworkCheckpointScheduler.Tick"/> execution.
    /// </summary>
    public sealed record RoamingNetworkCheckpointTickResult(RoamingNetworkCheckpoint?                  CreatedCheckpoint,
                                                            IReadOnlyList<RoamingNetworkAttestation>   RefreshedAttestations,
                                                            Int32                                      CoSignedCheckpoints,
                                                            Boolean                                    Compacted,
                                                            String?                                    ErrorResponse = null);


    /// <summary>
    /// Automated checkpoint proposer, RNO quorum checkpoint co-signer, attestation refresher, and compaction coordinator
    /// for a <see cref="RoamingNetworkHistory"/> (SPECIFICATION.md, sections 8.5, 10.2, 10.3 and 10.6).
    /// </summary>
    public sealed class RoamingNetworkCheckpointScheduler : IAsyncDisposable
    {

        #region Data

        private readonly RoamingNetworkCheckpointSchedulerOptions  options;
        private readonly Func<RoamingNetworkCheckpoint, Boolean>    compactsTo;
        private readonly Func<RoamingNetworkCheckpoint, Boolean>    compactedToBefore;
        private readonly TimeProvider                              timeProvider;
        private readonly Lock                                      tickLock = new ();
        private          CancellationTokenSource?                  cts;
        private          Task?                                     loopTask;
        private          DateTimeOffset                            startedAt;

        #endregion

        #region Properties

        /// <summary>
        /// The managed history.
        /// </summary>
        public RoamingNetworkHistory  History    { get; }

        /// <summary>
        /// Raised when an error occurs during background execution.
        /// </summary>
        public event Action<RoamingNetworkCheckpointScheduler, String, Exception?>? OnError;

        #endregion

        #region Constructor(s)

        public RoamingNetworkCheckpointScheduler(RoamingNetworkHistory                      History,
                                                 RoamingNetworkCheckpointSchedulerOptions?  Options   = null)
        {

            ArgumentNullException.ThrowIfNull(History);

            this.History       = History;
            this.options       = Options ?? new RoamingNetworkCheckpointSchedulerOptions();
            this.timeProvider  = this.options.TimeProvider ?? TimeProvider.System;
            this.startedAt     = this.timeProvider.GetUtcNow();

            // The history compacts by the size of its log to the checkpoints this scheduler compacts to, too
            // (SPECIFICATION.md, section 10.6).
            this.compactedToBefore    = this.History.CompactsTo;
            this.compactsTo           = IsCheckpointEligibleForCompaction;
            this.History.CompactsTo   = this.compactsTo;

            if (this.options.CoSignPeerCheckpoints)
            {
                this.History.OnCheckpoint           += OnCheckpointTaken;
                this.History.OnCheckpointSignatures += OnCheckpointSignaturesTaken;
            }

        }

        #endregion


        #region Start() / Tick(Now = null)

        /// <summary>
        /// Start the background periodic scheduler loop.
        /// </summary>
        public void Start()
        {

            lock (tickLock)
            {

                if (cts is not null)
                    return;

                startedAt  = timeProvider.GetUtcNow();
                cts        = new CancellationTokenSource();
                loopTask   = RunAsync(cts.Token);

            }

        }

        /// <summary>
        /// Execute one deterministic scheduler cycle at <paramref name="Now"/> (or the current UTC time): refresh stale
        /// head attestations, co-sign any peer checkpoints missing this hub's RNO signature, propose a new checkpoint if
        /// due, and compact if quorum + witness thresholds are met.
        /// </summary>
        public RoamingNetworkCheckpointTickResult Tick(DateTimeOffset? Now = null)
        {

            lock (tickLock)
            {

                var now                    = Now ?? timeProvider.GetUtcNow();
                var refreshedAttestations  = Array.Empty<RoamingNetworkAttestation>() as IReadOnlyList<RoamingNetworkAttestation>;
                var coSignedCount          = 0;
                RoamingNetworkCheckpoint? createdCheckpoint = null;
                var compacted              = false;
                String? errorResponse      = null;

                if (options.RefreshAttestations && !History.AttestationSigners.IsDefaultOrEmpty)
                    refreshedAttestations = History.RefreshAttestations(now);

                if (options.CoSignPeerCheckpoints && !History.CheckpointSigners.IsDefaultOrEmpty)
                {
                    foreach (var checkpoint in History.Checkpoints)
                        if (History.TryCoSignCheckpoint(checkpoint.Id, out _, out var added, out _, now) && added.Count > 0)
                            coSignedCount++;
                }

                if (options.MakeCheckpoints)
                {

                    var latest  = History.LatestCheckpoint;
                    var anchor  = latest?.CreatedAt ?? startedAt;
                    var due     = now - anchor >= options.CheckpointInterval &&
                                  (latest is null
                                       ? History.Head.Commit.Id != History.Root.Id
                                       : History.Head.Commit.Id != latest.CommitId);

                    if (due)
                    {
                        if (History.TryMakeCheckpoint(out var checkpoint, out var checkpointError, CreatedAt: now))
                            createdCheckpoint = checkpoint;
                        else
                            errorResponse = checkpointError;
                    }

                }

                if (options.AutoCompact && CanCompactNow())
                {
                    var rootBefore = History.Root.Id;
                    if (History.Compact(out var compactError, IsCheckpointEligibleForCompaction))
                        compacted = History.Root.Id != rootBefore;
                    else
                        errorResponse ??= compactError;
                }

                return new RoamingNetworkCheckpointTickResult(createdCheckpoint,
                                                              refreshedAttestations,
                                                              coSignedCount,
                                                              compacted,
                                                              errorResponse);

            }

        }

        #endregion


        #region (private) Event handlers & background loop

        private void OnCheckpointTaken(RoamingNetworkCheckpoint Checkpoint)
        {

            // OnCheckpoint fires while History holds historyLock: schedule co-signing asynchronously so we never re-enter
            // or hold up commit/checkpoint callers.
            if (History.CheckpointSigners.IsDefaultOrEmpty)
                return;

            if (History.CheckpointSigners.All(signer => Checkpoint.Signatures.Any(held => held.KeyId == signer.KeyId && held.Role == signer.Role)))
                return;

            _ = Task.Run(() => {
                try
                {
                    History.TryCoSignCheckpoint(Checkpoint.Id, out _, out _, out _, timeProvider.GetUtcNow());

                    if (options.AutoCompact && CanCompactNow())
                        History.Compact(out _, IsCheckpointEligibleForCompaction);
                }
                catch (Exception e)
                {
                    RaiseError("Co-signing peer checkpoint failed: " + e.Message, e);
                }
            });

        }

        private void OnCheckpointSignaturesTaken(RoamingNetworkCheckpoint                      Checkpoint,
                                                 IReadOnlyList<RoamingNetworkCommitSignature>  NewSignatures)
        {

            if (!options.AutoCompact || NewSignatures.Count == 0)
                return;

            _ = Task.Run(() => {
                try
                {
                    if (CanCompactNow())
                        History.Compact(out _, IsCheckpointEligibleForCompaction);
                }
                catch (Exception e)
                {
                    RaiseError("Automatic compaction after checkpoint signatures failed: " + e.Message, e);
                }
            });

        }

        private Boolean CanCompactNow()
        {

            var headRev = History.Head.Commit.Revision;
            var retain  = History.Retention.RetainCommits;

            if (retain >= headRev)
                return false;

            var maxRootRev = headRev - retain;
            var curRootRev = History.Root.Revision;

            return History.Checkpoints.Any(cp => cp.Revision > curRootRev &&
                                                 cp.Revision <= maxRootRev &&
                                                 IsCheckpointEligibleForCompaction(cp));

        }

        private Boolean IsCheckpointEligibleForCompaction(RoamingNetworkCheckpoint Checkpoint)
        {

            if (!History.HasOperatorQuorumOnCheckpoint(Checkpoint))
                return false;

            if (options.RequiredWitnessSignaturesForCompaction > 0 &&
                TrustedWitnessOrganizationsOn(Checkpoint) < options.RequiredWitnessSignaturesForCompaction)
            {
                return false;
            }

            return true;

        }

        /// <summary>
        /// The number of trusted witness organizations whose valid signatures the given checkpoint carries: a signature of
        /// a witness not trusted here, by another key than the one trusted for it, by a key not valid at its signedAt or
        /// not for signing as a party, or that does not verify, is passed over, and so is a second one of the same key.
        /// </summary>
        private Int32 TrustedWitnessOrganizationsOn(RoamingNetworkCheckpoint Checkpoint)
        {

            var organizations  = new HashSet<String>(StringComparer.Ordinal);
            var keys           = new HashSet<String>(StringComparer.Ordinal);

            foreach (var signature in Checkpoint.Signatures)
            {

                if (signature.Role != RoamingNetworkCommitSignatureRoles.Witness)
                    continue;

                if (options.TrustedWitnesses.FirstOrDefault(witness => witness.Witness == signature.Signer && witness.Key.Id == signature.KeyId) is TrustedWitness witness &&
                    witness.Key.IsValidAt(signature.SignedAt)  &&
                    witness.Key.MaySign(POIKeyUsages.Party)    &&
                    !keys.Contains(witness.Key.Id)             &&
                    Checkpoint.VerifySignature(signature, witness.Key.Key, witness.Key.Id, out _))
                {

                    keys.Add(witness.Key.Id);

                    String? organization = null;

                    organizations.Add(options.WitnessOrganizations is not null &&
                                      options.WitnessOrganizations.TryGetValue(witness.Witness, out organization)
                                          ? organization
                                          : $"id:{witness.Witness}");

                }

            }

            return organizations.Count;

        }

        private async Task RunAsync(CancellationToken CancellationToken)
        {

            using var timer = new PeriodicTimer(options.PollInterval, timeProvider);

            while (!CancellationToken.IsCancellationRequested)
            {

                try
                {
                    Tick(timeProvider.GetUtcNow());
                }
                catch (Exception e)
                {
                    RaiseError("Checkpoint scheduler tick failed: " + e.Message, e);
                }

                try
                {
                    if (!await timer.WaitForNextTickAsync(CancellationToken))
                        break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }

            }

        }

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

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            History.OnCheckpoint           -= OnCheckpointTaken;
            History.OnCheckpointSignatures -= OnCheckpointSignaturesTaken;

            if (History.CompactsTo == compactsTo)
                History.CompactsTo = compactedToBefore;

            CancellationTokenSource? toCancel;
            Task?                    toWait;

            lock (tickLock)
            {
                toCancel  = cts;
                toWait    = loopTask;
                cts       = null;
                loopTask  = null;
            }

            if (toCancel is not null)
            {
                await toCancel.CancelAsync();
                toCancel.Dispose();
            }

            if (toWait is not null)
            {
                try { await toWait; } catch { }
            }

        }

        #endregion

    }

}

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
using System.Runtime.CompilerServices;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What became of a change set given to be signed by the holders of a quorum, or of its withdrawal.
    /// </summary>
    public enum RoamingNetworkCoSigningStatus
    {

        /// <summary>
        /// It waits for the signatures still missing.
        /// </summary>
        Pending,

        /// <summary>
        /// Its owners signed it, and it was committed now.
        /// </summary>
        Committed,

        /// <summary>
        /// It was committed before: nothing changed.
        /// </summary>
        AlreadyCommitted,

        /// <summary>
        /// It was withdrawn by an owner of one of its changes, and waits no longer.
        /// </summary>
        Withdrawn,

        /// <summary>
        /// It was refused, e.g. as a signature is invalid, no owner signed it, or it fits no version; a change set waiting
        /// for signatures was dropped, when it can never be committed.
        /// </summary>
        Refused,

        /// <summary>
        /// No change set of this identification waits for signatures.
        /// </summary>
        NotFound

    }


    /// <summary>
    /// The result of giving a change set to be signed by the holders of a quorum, or of withdrawing one.
    /// </summary>
    /// <param name="Status">The outcome.</param>
    /// <param name="ChangeSet">The change set with the signatures it has, unless refused or not found.</param>
    /// <param name="Missing">The signatures still missing, by change, while it waits.</param>
    /// <param name="Commit">Its commit, when committed now or before.</param>
    /// <param name="ErrorResponse">Why it was refused.</param>
    /// <param name="Withdrawal">Its signed withdrawal, when withdrawn now.</param>
    public sealed record RoamingNetworkCoSigningResult(RoamingNetworkCoSigningStatus       Status,
                                                       RoamingNetworkChangeSet?            ChangeSet       = null,
                                                       IReadOnlyList<String>?              Missing         = null,
                                                       RoamingNetworkCommit?               Commit          = null,
                                                       String?                             ErrorResponse   = null,
                                                       RoamingNetworkChangeSetWithdrawal?  Withdrawal      = null)
    {

        /// <summary>
        /// Whether the change set is part of the history now.
        /// </summary>
        public Boolean IsCommitted
            => Status is RoamingNetworkCoSigningStatus.Committed or RoamingNetworkCoSigningStatus.AlreadyCommitted;

        /// <summary>
        /// The JSON representation of this result: its status, the change set, its withdrawal, the signatures missing, the
        /// identification of its commit and why it was refused, as far as they are known.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(
                           new JProperty("status", Status switch {
                                                       RoamingNetworkCoSigningStatus.Pending           => "pending",
                                                       RoamingNetworkCoSigningStatus.Committed         => "committed",
                                                       RoamingNetworkCoSigningStatus.AlreadyCommitted  => "alreadyCommitted",
                                                       RoamingNetworkCoSigningStatus.Withdrawn         => "withdrawn",
                                                       RoamingNetworkCoSigningStatus.NotFound          => "notFound",
                                                       _                                               => "refused"
                                                   })
                       );

            if (ChangeSet is not null)
                json.Add("changeSet",     ChangeSet.ToJSON(Embedded: true));

            if (Withdrawal is not null)
                json.Add("withdrawal",    Withdrawal.ToJSON(Embedded: true));

            if (Missing is not null && Missing.Count > 0)
                json.Add("missing",       new JArray(Missing));

            if (Commit is not null)
                json.Add("commitId",      Commit.Id.ToString());

            if (ErrorResponse is not null)
                json.Add("description",   ErrorResponse);

            return json;

        }

    }


    /// <summary>
    /// Called for every change set that starts or keeps waiting for signatures, or waits no longer, while the history is
    /// locked: return quickly and do not change the history from here.
    /// </summary>
    /// <param name="Result">The change set with the signatures it has and those still missing, or why it waits no longer.</param>
    public delegate void OnRoamingNetworkPendingChangeSetDelegate(RoamingNetworkCoSigningResult Result);


    public sealed partial class RoamingNetworkHistory
    {

        #region (private) class PendingCheck

        /// <summary>
        /// The result of checking the signatures of a change set waiting for them, for its readers: valid as long as the
        /// tips and the checkpoints of the history are these, which decide the version it fits, and so its keys.
        /// </summary>
        private sealed record PendingCheck(ImmutableArray<RoamingNetworkCommit_Id>   Tips,
                                           ImmutableList<RoamingNetworkCheckpoint>   Checkpoints,
                                           RoamingNetworkCoSigningResult             Result);

        #endregion

        #region Data

        /// <summary>
        /// The change sets waiting for the signatures of their owners, in the order they came, by their identifications.
        /// </summary>
        private readonly OrderedDictionary<ChangeSet_Id, RoamingNetworkChangeSet>        pendingChangeSets  = new ();

        /// <summary>
        /// Since when each change set waiting for signatures waits, by the clock of this server: one waiting longer than
        /// PendingChangeSetExpiry waits no longer (POI3-ISSUES.md S24).
        /// </summary>
        private readonly Dictionary<ChangeSet_Id, DateTimeOffset>                        pendingSince       = [];

        /// <summary>
        /// The change sets withdrawn while they waited, by the commit of the version each one was made for and its signed
        /// withdrawal: refused again until that version is too old for them anyway, which bounds them (SPECIFICATION.md,
        /// section 4.2; POI3-ISSUES.md S26).
        /// </summary>
        private readonly Dictionary<ChangeSet_Id, (RoamingNetworkCommit_Id MadeFor, RoamingNetworkChangeSetWithdrawal? Withdrawal)>  withdrawn  = [];

        /// <summary>
        /// The checks of the change sets waiting for signatures, by each one with the signatures it has: one with new
        /// signatures is another one, and one no longer waiting lets go of its check.
        /// </summary>
        private readonly ConditionalWeakTable<RoamingNetworkChangeSet, PendingCheck>     pendingChecks      = new ();

        private          Int64                                                           pendingCheckCount;

        /// <summary>
        /// Whether a commit let go of change sets waiting for signatures, which are shown with its tips.
        /// </summary>
        private          Boolean                                                         pendingChangeSetsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// How many change sets may wait for signatures at once; 1,000 by default.
        /// </summary>
        public UInt32 MaxPendingChangeSets { get; set; } = 1000;

        /// <summary>
        /// How many change sets of one party may wait for signatures at once, counted for the party of the first signature
        /// of each one: so no party takes the places of the others, the roaming network operator's among them; 50 by
        /// default (POI3-ISSUES.md S24).
        /// </summary>
        public UInt32 MaxPendingChangeSetsPerParty { get; set; } = 50;

        /// <summary>
        /// How long a change set waits for signatures at most, from when it began to wait here; 30 days by default
        /// (POI3-ISSUES.md S24).
        /// </summary>
        public TimeSpan PendingChangeSetExpiry { get; set; } = TimeSpan.FromDays(30);

        /// <summary>
        /// The change sets waiting for the signatures of their owners (SPECIFICATION.md, section 4.2), with those they
        /// have, in the order they came. Read without the lock.
        /// </summary>
        public IReadOnlyList<RoamingNetworkChangeSet> PendingChangeSets
            => View.PendingChangeSets;

        /// <summary>
        /// The signed withdrawals of change sets whose target versions are still recent enough to be committed
        /// (SPECIFICATION.md, section 4.2), so peers catching up learn what was withdrawn while disconnected.
        /// </summary>
        public IReadOnlyList<RoamingNetworkChangeSetWithdrawal> ActiveWithdrawals
        {
            get
            {
                lock (historyLock)
                {

                    var active = new List<RoamingNetworkChangeSetWithdrawal>();

                    foreach (var (changeSetId, entry) in withdrawn.ToArray())
                    {

                        if (!IsStillWithdrawn(entry.MadeFor))
                        {
                            withdrawn.Remove(changeSetId);
                            continue;
                        }

                        if (entry.Withdrawal is not null)
                            active.Add(entry.Withdrawal);

                    }

                    return active;

                }
            }
        }

        /// <summary>
        /// The number of times this history checked the signatures of a change set waiting for them for its readers
        /// (TryGetPendingChangeSet): once per change set with the signatures it has, while the tips and the checkpoints
        /// stay the same, not with every read.
        /// </summary>
        public Int64 PendingChangeSetChecks
            => Interlocked.Read(ref pendingCheckCount);

        #endregion

        #region Events

        /// <summary>
        /// Called for every change set that starts or keeps waiting for signatures, or waits no longer, while the history
        /// is locked: return quickly and do not change the history from here.
        /// </summary>
        public event OnRoamingNetworkPendingChangeSetDelegate?  OnPendingChangeSet;

        #endregion


        #region TryGetPendingChangeSet(ChangeSetId, out Result)

        /// <summary>
        /// The change set of the given identification waiting for signatures, with those it has and those still missing.
        /// Read without the lock: its signatures are checked once, in the version it fits, and checked again only once it
        /// has new ones, or the tips or the checkpoints of the history changed (PendingChangeSetChecks).
        /// </summary>
        /// <param name="ChangeSetId">The identification of the change set.</param>
        /// <param name="Result">The change set, its signatures and those still missing.</param>
        public Boolean TryGetPendingChangeSet(ChangeSet_Id                                             ChangeSetId,
                                              [NotNullWhen(true)] out RoamingNetworkCoSigningResult?   Result)
        {

            var view = View;

            if (!view.PendingIndex.TryGetValue(ChangeSetId, out var changeSet))
            {
                Result = null;
                return false;
            }

            if (pendingChecks.TryGetValue(changeSet, out var check) &&
                check.Tips        == view.Tips                       &&
                check.Checkpoints == view.Checkpoints)
            {
                Result = check.Result;
                return true;
            }

            Interlocked.Increment(ref pendingCheckCount);

            Result = FindVersionFor(changeSet, view, out _) is (_, RoamingNetwork version) &&
                     version.TryCheckCoSigning(changeSet, out var missing, out _, out _)
                         ? new (RoamingNetworkCoSigningStatus.Pending, changeSet, missing)
                         : new (RoamingNetworkCoSigningStatus.Pending, changeSet);

            pendingChecks.AddOrUpdate(changeSet, new PendingCheck(view.Tips, view.Checkpoints, Result));

            return true;

        }

        #endregion

        #region CoSign(ChangeSet, VerifySignature = null, At = null)

        /// <summary>
        /// Give the given change set to be signed by the holders of a quorum, or add the signatures it has to the change
        /// set of its identification waiting already (SPECIFICATION.md, section 4.2). It must be identified by its content and
        /// have changes (section 4), fit a version, every signature
        /// must be valid, by a key valid at its creation and when it is taken, by the clock of this server, it must not be
        /// created later than then, and an owner of one of its changes must have signed it. Once its owners signed it, by as
        /// many holders as their quorums need, it is committed; until then it waits, here, and is kept by the store.
        /// </summary>
        /// <param name="ChangeSet">The change set, signed by an owner of one of its changes at least.</param>
        /// <param name="VerifySignature">An optional verifier of its signatures, in addition to those of its owners.</param>
        /// <param name="At">When it is taken, now by default.</param>
        public RoamingNetworkCoSigningResult CoSign(RoamingNetworkChangeSet            ChangeSet,
                                                    VerifyChangeSetSignatureDelegate?  VerifySignature   = null,
                                                    DateTimeOffset?                    At                = null)
        {

            lock (historyLock)
            {

                if (ChangeSet is null)
                    return Refused("The given change set must not be null!");

                if (ChangeSet.RoamingNetworkId != RoamingNetworkId)
                    return Refused($"The change set is for the roaming network '{ChangeSet.RoamingNetworkId}', not for '{RoamingNetworkId}'!");

                if (ClosedError() is String closed)
                    return Refused(closed);

                foreach (var signature in ChangeSet.Signatures)
                    if (SignatureAlgorithmError(signature.Algorithm, "a signature of the change set") is String algorithmError)
                        return Refused(algorithmError);

                // Identified by its content: committed before, or waiting already, is then this change set.
                if (ChangeSetError(ChangeSet) is String changeSetError)
                    return Refused(changeSetError);

                // Committed already, e.g. taken from another server: with the signatures given here as well, and signed
                // here as well (WithChangeSetSignaturesOf, SignedHereAsWell).
                if (FindCommitted(ChangeSet) is RoamingNetworkCommit committed)
                    return new (RoamingNetworkCoSigningStatus.AlreadyCommitted, ChangeSet, Commit: SignedHereAsWell(WithChangeSetSignaturesOf(committed, ChangeSet, VerifySignature)));

                if (WithdrawnError(ChangeSet) is String withdrawnError)
                    return Refused(withdrawnError);

                // Taken now: by the clock of this server, which also lets go of the change sets waiting too long.
                var at = At ?? Timestamp.Now;

                DropExpiredPendingChangeSets(at);

                #region The signatures of the change set waiting already, and the new ones

                var waiting    = pendingChangeSets.TryGetValue(ChangeSet.Id, out var pending) ? pending : null;
                var changeSet  = ChangeSet;

                if (waiting is not null)
                {

                    if (!JToken.DeepEquals(waiting.  ToJSON(Embedded: true, IncludeSignatures: false),
                                           ChangeSet.ToJSON(Embedded: true, IncludeSignatures: false)))
                    {
                        return Refused($"The change set '{ChangeSet.Id}' is another one than the change set of this identification waiting for signatures!");
                    }

                    changeSet = waiting.WithSignatures([ .. waiting.Signatures,
                                                         .. ChangeSet.Signatures.Where(signature => !waiting.Signatures.Contains(signature)) ]);

                }

                #endregion

                // The union of the signatures gathered so far must stay within what a change set may carry, and no key may
                // sign it twice: the store and the peers read it back with the same limit (SPECIFICATION.md, section 4.2).
                if (ChangeSetSignatureError(changeSet) is String signatureCountError)
                    return Refused(signatureCountError);

                if (FindVersionFor(changeSet, out var staleError) is not (_, RoamingNetwork version))
                    return Dropped(waiting, staleError ?? "The change set fits no version of this history: prepare it again for the head!");

                // Its keys valid also now, by the clock of this server, and created no later than now.
                if (changeSet.CreatedAt > at + MaxClockSkew)
                    return Refused($"The change set was created at {changeSet.CreatedAt.ToISO8601()}, later than now, {at.ToISO8601()}!");

                if (!version.TryCheckCoSigning(changeSet, out var missing, out var signedByAnOwner, out var signatureError, [ changeSet.CreatedAt, at ]))
                    return Refused(signatureError);

                if (!signedByAnOwner)
                    return Refused("A change set waits for the signatures of its owners only once an owner of one of its changes signed it!");

                if (VerifySignature is not null)
                    for (var index = 0; index < changeSet.Signatures.Length; index++)
                        if (!VerifySignature(changeSet, changeSet.Signatures[index]))
                            return Refused($"Signature {index} ('{changeSet.Signatures[index].KeyId}') is invalid!");

                #region Signed by its owners: committed

                if (missing.Count == 0)
                {

                    // Its signatures gathered here, waiting, in the order they came: committed in one (InSignatureOrder).
                    // Given complete at once, in the order it is signed in.
                    var commitResult = Commit(waiting is not null ? InSignatureOrder(changeSet) : changeSet, VerifySignature, at);

                    if (commitResult.IsCommitted)
                    {

                        // Committed: Remember(…) let it go already, and told the subscribers.
                        return new (commitResult.Status == RoamingNetworkCommitStatus.Committed
                                        ? RoamingNetworkCoSigningStatus.Committed
                                        : RoamingNetworkCoSigningStatus.AlreadyCommitted,
                                    changeSet,
                                    Commit: commitResult.Commit);

                    }

                    return Dropped(waiting, commitResult.ErrorResponse ?? "The change set was not committed!");

                }

                #endregion

                #region Not yet: it waits

                if (waiting is null)
                {

                    if (pendingChangeSets.Count >= MaxPendingChangeSets)
                        return Refused($"There are {pendingChangeSets.Count} change sets waiting for signatures, as many as may wait!");

                    var party = PartyOfFirstSignature(changeSet, version);

                    if (pendingChangeSets.Values.Count(other => FindVersionFor(other) is (_, RoamingNetwork otherVersion) &&
                                                                PartyOfFirstSignature(other, otherVersion) == party) >= MaxPendingChangeSetsPerParty)
                    {
                        return Refused($"There are {MaxPendingChangeSetsPerParty} change sets of {party} waiting for signatures, as many as one party may have waiting!");
                    }

                    // Whether it will be committed once its owners signed it.
                    if (!version.TryApplyPendingChangeSet(changeSet, out _, out var applyError))
                        return Refused(applyError);

                }

                else if (changeSet.Signatures.Length == waiting.Signatures.Length)
                    return new (RoamingNetworkCoSigningStatus.Pending, waiting, missing);

                // Kept before it is shown: a store failing keeps it from waiting.
                var since = pendingSince.TryGetValue(changeSet.Id, out var waitingSince) ? waitingSince : at;

                try
                {
                    StoreAppend(RoamingNetworkHistoryLogEntry.ForPendingChangeSet(changeSet, since));
                }
                catch (Exception e)
                {
                    RaiseStoreError("The change set can not be stored: " + e.Message, e);
                    return Refused(StoreRefused("The change set"));
                }

                pendingChangeSets[changeSet.Id] = changeSet;
                pendingSince     [changeSet.Id] = since;
                PublishPendingChangeSets();

                var pendingResult = new RoamingNetworkCoSigningResult(RoamingNetworkCoSigningStatus.Pending, changeSet, missing);

                Announce(pendingResult);

                return pendingResult;

                #endregion

            }

        }

        #endregion

        #region AddPendingSignatures(ChangeSetId, Signatures, VerifySignature = null)

        /// <summary>
        /// Add the given signatures to the change set of the given identification waiting for signatures; as CoSign(…) of
        /// it with them.
        /// </summary>
        /// <param name="ChangeSetId">The identification of the change set.</param>
        /// <param name="Signatures">Its new signatures.</param>
        /// <param name="VerifySignature">An optional verifier of its signatures, in addition to those of its owners.</param>
        public RoamingNetworkCoSigningResult AddPendingSignatures(ChangeSet_Id                                    ChangeSetId,
                                                                  IEnumerable<RoamingNetworkChangeSetSignature>   Signatures,
                                                                  VerifyChangeSetSignatureDelegate?               VerifySignature   = null)
        {

            lock (historyLock)
            {

                if (!pendingChangeSets.TryGetValue(ChangeSetId, out var waiting))
                    return new (RoamingNetworkCoSigningStatus.NotFound, ErrorResponse: $"No change set '{ChangeSetId}' waits for signatures!");

                return CoSign(waiting.WithSignatures([ .. Signatures ]), VerifySignature);

            }

        }

        #endregion

        #region Withdraw(Withdrawal, At = null)

        /// <summary>
        /// Withdraw the change set waiting for signatures that the given withdrawal names: signed by a key of an owner of
        /// one of its changes, of the version it fits, valid when it was withdrawn and when it is taken. One fitting no
        /// version waits no longer anyway. Withdrawn, it is refused again until the version it was made for is too old
        /// for it anyway: submitted again, it needs new signatures (POI3-ISSUES.md S26).
        /// </summary>
        /// <param name="Withdrawal">The withdrawal.</param>
        /// <param name="At">When it is taken, now by default.</param>
        public RoamingNetworkCoSigningResult Withdraw(RoamingNetworkChangeSetWithdrawal  Withdrawal,
                                                      DateTimeOffset?                    At   = null)
        {

            lock (historyLock)
            {

                if (Withdrawal is null)
                    return Refused("The given withdrawal must not be null!");

                if (Withdrawal.RoamingNetworkId != RoamingNetworkId)
                    return Refused($"The withdrawal is for the roaming network '{Withdrawal.RoamingNetworkId}', not for '{RoamingNetworkId}'!");

                if (!pendingChangeSets.TryGetValue(Withdrawal.ChangeSetId, out var waiting))
                    return new (RoamingNetworkCoSigningStatus.NotFound, ErrorResponse: $"No change set '{Withdrawal.ChangeSetId}' waits for signatures!");

                if (SignatureAlgorithmError(Withdrawal.Algorithm, "the withdrawal") is String algorithmError)
                    return Refused(algorithmError);

                if (FindVersionFor(waiting) is not (RoamingNetworkCommit madeFor, RoamingNetwork version))
                    return Dropped(waiting, "The change set fits no version of this history: prepare it again for the head!");

                if (!version.TryCheckWithdrawal(Withdrawal, waiting, out var withdrawalError, At ?? Timestamp.Now))
                    return Refused(withdrawalError);

                try
                {
                    StoreAppend(RoamingNetworkHistoryLogEntry.ForPendingChangeSetWithdrawn(waiting.Id, madeFor.Id, Withdrawal));
                    TakeWithdrawn(waiting.Id, madeFor.Id, Withdrawal);
                    PublishPendingChangeSets();
                }
                catch (Exception e)
                {
                    RaiseStoreError("The withdrawal can not be stored: " + e.Message, e);
                    return Refused(StoreRefused("The withdrawal"));
                }

                var result = new RoamingNetworkCoSigningResult(RoamingNetworkCoSigningStatus.Withdrawn, waiting, Withdrawal: Withdrawal);

                Announce(result);

                return result;

            }

        }

        #endregion


        #region (private) DropUnfittingPendingChangeSets()

        /// <summary>
        /// Let go of the change sets waiting for signatures that fit no version any longer, e.g. after a compaction,
        /// while the history is locked.
        /// </summary>
        private void DropUnfittingPendingChangeSets()
        {

            foreach (var changeSet in pendingChangeSets.Values.ToArray())
                if (FindVersionFor(changeSet) is null)
                    Dropped(changeSet, "The change set fits no version of this history any longer!");

            foreach (var (changeSetId, entry) in withdrawn.ToArray())
                if (!IsStillWithdrawn(entry.MadeFor))
                    withdrawn.Remove(changeSetId);

        }

        #endregion

        #region (private) DropExpiredPendingChangeSets(At)

        /// <summary>
        /// Let go of the change sets waiting for signatures longer than PendingChangeSetExpiry at the given time, while the
        /// history is locked (POI3-ISSUES.md S24).
        /// </summary>
        private void DropExpiredPendingChangeSets(DateTimeOffset At)
        {

            foreach (var changeSet in pendingChangeSets.Values.ToArray())
                if (pendingSince.TryGetValue(changeSet.Id, out var since) && At - since > PendingChangeSetExpiry)
                    Dropped(changeSet, $"The change set waited for signatures since {since.ToISO8601()}, longer than a change set may wait!");

        }

        #endregion

        #region (private) WithdrawnError(ChangeSet) / IsStillWithdrawn(MadeFor) / TakeWithdrawn(ChangeSetId, MadeFor)

        /// <summary>
        /// Why the given change set is refused, while it, or one it was rebased from, was withdrawn and the version it was
        /// made for is not too old for it yet; null otherwise, forgetting a withdrawal of a version too old by now.
        /// </summary>
        private String? WithdrawnError(RoamingNetworkChangeSet ChangeSet)
        {

            foreach (var changeSetId in ChangeSetIds(ChangeSet))
                if (withdrawn.TryGetValue(changeSetId, out var entry))
                {

                    if (IsStillWithdrawn(entry.MadeFor))
                        return $"The change set '{changeSetId}' was withdrawn: submitted again, it needs new signatures, as a change set of its own!";

                    withdrawn.Remove(changeSetId);

                }

            return null;

        }

        /// <summary>
        /// Whether a change set made for the version of the given commit and withdrawn could still be committed, and so is
        /// still refused: the commit is held, and its version not too old for a change set (StaleVersionError).
        /// </summary>
        private Boolean IsStillWithdrawn(RoamingNetworkCommit_Id MadeFor)

            => commitIndex.TryGetValue(MadeFor, out var index) &&
               StaleVersionError(commits[index]) is null;

        /// <summary>
        /// Let go of the given change set waiting for signatures as withdrawn, remembering the commit of the version it was
        /// made for and its signed withdrawal.
        /// </summary>
        private void TakeWithdrawn(ChangeSet_Id                        ChangeSetId,
                                   RoamingNetworkCommit_Id             MadeFor,
                                   RoamingNetworkChangeSetWithdrawal?  Withdrawal   = null)
        {
            pendingChangeSets.Remove(ChangeSetId);
            pendingSince.     Remove(ChangeSetId);
            withdrawn[ChangeSetId] = (MadeFor, Withdrawal);
        }

        #endregion

        #region (private) PartyOfFirstSignature(ChangeSet, Version)

        /// <summary>
        /// The party whose key made the first signature of the given change set in the given version, what its quota of
        /// change sets waiting counts against; the key itself where no party of the version has it.
        /// </summary>
        private static String PartyOfFirstSignature(RoamingNetworkChangeSet  ChangeSet,
                                                    RoamingNetwork           Version)
        {

            var keyId = ChangeSet.Signatures.IsDefaultOrEmpty ? "" : ChangeSet.Signatures[0].KeyId;

            foreach (var (partyId, party) in Version.Parties)
                if (party.SigningKeys. Any(key => key.Id == keyId) ||
                    party.IdentityKeys.Any(key => key.Id == keyId))
                {
                    return partyId.ToString();
                }

            return $"the key '{keyId}'";

        }

        #endregion

        #region (private) PendingChangeSetLogEntries()

        /// <summary>
        /// The log entries of the change sets waiting for signatures, for a compacted store.
        /// </summary>
        private IEnumerable<RoamingNetworkHistoryLogEntry> PendingChangeSetLogEntries()

            => [ .. pendingChangeSets.Values.Select(changeSet => RoamingNetworkHistoryLogEntry.ForPendingChangeSet(changeSet, pendingSince.TryGetValue(changeSet.Id, out var since) ? since : null)),
                 .. withdrawn.Where (withdrawal => IsStillWithdrawn(withdrawal.Value.MadeFor)).
                              Select(withdrawal => RoamingNetworkHistoryLogEntry.ForPendingChangeSetWithdrawn(withdrawal.Key, withdrawal.Value.MadeFor, withdrawal.Value.Withdrawal)) ];

        #endregion

        #region (private) TakeStoredPendingChangeSet(Entry)

        /// <summary>
        /// Take the given log entry of a change set waiting for signatures, or no longer, while the history is loaded.
        /// </summary>
        private void TakeStoredPendingChangeSet(RoamingNetworkHistoryLogEntry Entry)
        {

            if (Entry.Type == RoamingNetworkHistoryLogEntryType.PendingChangeSetDropped)
            {
                pendingChangeSets.Remove(Entry.ChangeSetId!.Value);
                pendingSince.     Remove(Entry.ChangeSetId!.Value);
            }

            else if (Entry.Type == RoamingNetworkHistoryLogEntryType.PendingChangeSetWithdrawn)
                TakeWithdrawn(Entry.ChangeSetId!.Value, Entry.CommitId!.Value, Entry.Withdrawal);

            else if (Entry.ChangeSet is RoamingNetworkChangeSet changeSet && FindCommitted(changeSet) is null)
            {

                pendingChangeSets[changeSet.Id] = changeSet;

                // A store written before the time was kept: waiting since it was loaded.
                if (!pendingSince.ContainsKey(changeSet.Id))
                    pendingSince[changeSet.Id] = Entry.Since ?? Timestamp.Now;

            }

            // Shown once loaded, all of them at once (TryLoad(…)).

        }

        #endregion

        #region (private) ForgetPendingChangeSet(Commit, ChangeSet)

        /// <summary>
        /// Let go of the change set waiting for signatures of the given commit of a change set, or of those it was rebased
        /// from, while the history is locked: its commit tells the store it waits no longer.
        /// </summary>
        private void ForgetPendingChangeSet(RoamingNetworkCommit     Commit,
                                            RoamingNetworkChangeSet  ChangeSet)
        {
            foreach (var changeSetId in ChangeSetIds(ChangeSet))
                if (pendingChangeSets.Remove(changeSetId, out var waiting))
                {

                    pendingSince.Remove(changeSetId);

                    // Shown with the tips the commit changes, in one view (PublishTips()).
                    pendingChangeSetsChanged = true;

                    if (!loading)
                        Announce(new (RoamingNetworkCoSigningStatus.Committed, waiting, Commit: Commit));

                }
        }

        #endregion

        #region (private) Drop(ChangeSet) / Dropped(ChangeSet, ErrorResponse) / Refused(ErrorResponse) / Announce(Result)

        /// <summary>
        /// Let go of the given change set waiting for signatures, telling the store first.
        /// </summary>
        private void Drop(RoamingNetworkChangeSet ChangeSet)
        {
            StoreAppend(RoamingNetworkHistoryLogEntry.ForPendingChangeSetDropped(ChangeSet.Id));
            pendingChangeSets.Remove(ChangeSet.Id);
            pendingSince.     Remove(ChangeSet.Id);
            PublishPendingChangeSets();
        }

        /// <summary>
        /// Refused for the given reason; a change set waiting for signatures, when given, waits no longer, as it can
        /// never be committed.
        /// </summary>
        private RoamingNetworkCoSigningResult Dropped(RoamingNetworkChangeSet?  ChangeSet,
                                                      String                    ErrorResponse)
        {

            var result = Refused(ErrorResponse);

            if (ChangeSet is not null && pendingChangeSets.ContainsKey(ChangeSet.Id))
            {

                try
                {
                    Drop(ChangeSet);
                }
                catch (Exception e)
                {
                    RaiseStoreError("Letting a change set go can not be stored: " + e.Message, e);
                    return Refused(ErrorResponse + " " + StoreRefused("Letting it go"));
                }

                Announce(result with { ChangeSet = ChangeSet });

            }

            return result;

        }

        private static RoamingNetworkCoSigningResult Refused(String ErrorResponse)

            => new (RoamingNetworkCoSigningStatus.Refused, ErrorResponse: ErrorResponse);

        /// <summary>
        /// Tell the subscribers about the given change set waiting, or no longer: one failing must not keep it from the others.
        /// </summary>
        private void Announce(RoamingNetworkCoSigningResult Result)
        {
            foreach (var subscriber in OnPendingChangeSet?.GetInvocationList().Cast<OnRoamingNetworkPendingChangeSetDelegate>() ?? [])
            {
                try
                {
                    subscriber(Result);
                }
                catch
                { }
            }
        }

        #endregion

    }

}

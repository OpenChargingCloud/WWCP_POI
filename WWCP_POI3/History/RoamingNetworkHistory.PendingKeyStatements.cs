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

using System.Diagnostics.CodeAnalysis;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What became of a candidate key statement of the roaming network operator given to gather the identity-key
    /// signatures of its quorum (SPECIFICATION.md, section 4.2).
    /// </summary>
    public enum RoamingNetworkKeyStatementProposalStatus
    {

        /// <summary>
        /// It waits for identity-key signatures still missing of the quorum of the head or of its own quorum.
        /// </summary>
        Pending,

        /// <summary>
        /// Both the quorum of the head and its own quorum signed it: any holder's server can now make or co-sign the
        /// change set stating it.
        /// </summary>
        Ready,

        /// <summary>
        /// A commit stated it on the head, so it waits no longer.
        /// </summary>
        Committed,

        /// <summary>
        /// The operator of the head states this key statement already: nothing changed.
        /// </summary>
        AlreadyCommitted,

        /// <summary>
        /// It was refused, or dropped because a new head superseded it or its validity ended.
        /// </summary>
        Refused,

        /// <summary>
        /// No candidate key statement of this content digest waits here.
        /// </summary>
        NotFound

    }


    /// <summary>
    /// The result of proposing or co-signing a candidate key statement of the roaming network operator.
    /// </summary>
    /// <param name="Status">The outcome.</param>
    /// <param name="StatementId">The 64-character lowercase hexadecimal SHA-256 of its canonical content without signatures.</param>
    /// <param name="KeyStatement">The key statement with the signatures gathered so far, unless refused or not found.</param>
    /// <param name="Missing">What signatures are still missing while its status is Pending.</param>
    /// <param name="Commit">The commit stating it, when committed now or before.</param>
    /// <param name="ErrorResponse">Why it was refused or dropped.</param>
    public sealed record RoamingNetworkKeyStatementProposalResult(RoamingNetworkKeyStatementProposalStatus  Status,
                                                                  String?                                   StatementId     = null,
                                                                  RoamingNetworkKeyStatement?               KeyStatement    = null,
                                                                  IReadOnlyList<String>?                    Missing         = null,
                                                                  RoamingNetworkCommit?                     Commit          = null,
                                                                  String?                                   ErrorResponse   = null)
    {

        /// <summary>
        /// The JSON representation of this result: { status, statementId?, keyStatement?, missing?, commitId?, description? }.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(
                           new JProperty("status", Status switch {
                                                       RoamingNetworkKeyStatementProposalStatus.Pending           => "pending",
                                                       RoamingNetworkKeyStatementProposalStatus.Ready             => "ready",
                                                       RoamingNetworkKeyStatementProposalStatus.Committed         => "committed",
                                                       RoamingNetworkKeyStatementProposalStatus.AlreadyCommitted  => "alreadyCommitted",
                                                       RoamingNetworkKeyStatementProposalStatus.NotFound          => "notFound",
                                                       _                                                          => "refused"
                                                   })
                       );

            if (StatementId is not null)
                json.Add("statementId",   StatementId);

            if (KeyStatement is not null)
                json.Add("keyStatement",  KeyStatement.ToJSON(Embedded: true));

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
    /// Called for every candidate key statement that starts or keeps waiting for signatures, becomes ready, or waits no
    /// longer, while the history is locked: return quickly and do not change the history from here.
    /// </summary>
    /// <param name="Result">The candidate key statement with the signatures it has and what is missing, or why it waits no longer.</param>
    public delegate void OnRoamingNetworkPendingKeyStatementDelegate(RoamingNetworkKeyStatementProposalResult Result);


    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        /// <summary>
        /// Candidate key statements of the roaming network operator waiting for quorum signatures or ready for their
        /// change set to be made, in the order they came, by their content digests (SPECIFICATION.md, section 4.2).
        /// </summary>
        private readonly OrderedDictionary<String, RoamingNetworkKeyStatement>  pendingKeyStatements       = new (StringComparer.Ordinal);

        /// <summary>
        /// Since when each candidate key statement waits here, by the clock of this server.
        /// </summary>
        private readonly Dictionary<String, DateTimeOffset>                     pendingKeyStatementSince   = new (StringComparer.Ordinal);

        /// <summary>
        /// Whether a commit changed the candidate key statements waiting, published together with the tips.
        /// </summary>
        private          Boolean                                                pendingKeyStatementsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// How many candidate key statements of the roaming network operator may wait here at once; 32 by default
        /// (SPECIFICATION.md, section 4.2).
        /// </summary>
        public UInt32 MaxPendingKeyStatements { get; set; } = 32;

        /// <summary>
        /// The candidate key statements of the roaming network operator waiting for signatures or ready for their change
        /// set to be made (SPECIFICATION.md, section 4.2), in the order they came. Read without the lock.
        /// </summary>
        public IReadOnlyList<RoamingNetworkKeyStatement> PendingKeyStatements
            => View.PendingKeyStatements;

        #endregion

        #region Events

        /// <summary>
        /// Called for every candidate key statement that starts or keeps waiting for signatures, becomes ready, or waits
        /// no longer, while the history is locked: return quickly and do not change the history from here.
        /// </summary>
        public event OnRoamingNetworkPendingKeyStatementDelegate?  OnPendingKeyStatement;

        #endregion


        #region TryGetPendingKeyStatement(StatementId, out Result)

        /// <summary>
        /// The candidate key statement of the given content digest waiting for signatures or ready, with what is still
        /// missing against the current head.
        /// </summary>
        /// <param name="StatementId">The 64-character lowercase hexadecimal SHA-256 of its canonical content without signatures.</param>
        /// <param name="Result">The candidate key statement and its status.</param>
        public Boolean TryGetPendingKeyStatement(String                                                            StatementId,
                                                 [NotNullWhen(true)] out RoamingNetworkKeyStatementProposalResult? Result)
        {

            if (String.IsNullOrWhiteSpace(StatementId) ||
                !View.PendingKeyStatementIndex.TryGetValue(StatementId, out var keyStatement))
            {
                Result = null;
                return false;
            }

            var currentHead = Head.RoamingNetwork;

            if (currentHead.Operator is RoamingNetworkOperator op &&
                TryEvaluateKeyStatementSignatures(keyStatement, op, keyStatement.SignedAt, checkCurrentValidityNow: false, out var missing, out _))
            {
                Result = new (missing.Count == 0
                                  ? RoamingNetworkKeyStatementProposalStatus.Ready
                                  : RoamingNetworkKeyStatementProposalStatus.Pending,
                              StatementId,
                              keyStatement,
                              missing);
            }
            else
            {
                Result = new (RoamingNetworkKeyStatementProposalStatus.Pending,
                              StatementId,
                              keyStatement);
            }

            return true;

        }

        #endregion

        #region ProposeKeyStatement(KeyStatement, At = null)

        /// <summary>
        /// Propose a candidate key statement of the roaming network operator, or add the identity-key signatures it carries
        /// to the candidate of the same content digest waiting already (SPECIFICATION.md, section 4.2).
        /// </summary>
        /// <remarks>
        /// Accepted only when the head's operator names identity keys, the statement names this roaming network and
        /// operator, satisfies the quorum and holder-preservation rules of section 4.1, follows the head's key statement
        /// in time (section 8.6), every signature is valid by an identity key of the head's operator or of the statement
        /// itself valid at signedAt, and at least one signature is by an identity key of the head's operator valid now.
        /// Signatures for the same content digest are merged and ordered by keyId so all servers converge on the identical
        /// keyStatement representation and afterETags.
        /// </remarks>
        /// <param name="KeyStatement">The candidate key statement, signed by at least one identity key.</param>
        /// <param name="At">When it is taken, now by default.</param>
        public RoamingNetworkKeyStatementProposalResult ProposeKeyStatement(RoamingNetworkKeyStatement  KeyStatement,
                                                                            DateTimeOffset?             At   = null)
        {

            lock (historyLock)
            {

                if (KeyStatement is null)
                    return RefusedKeyStatement(null, "The given key statement must not be null!");

                if (KeyStatement.RoamingNetworkId != RoamingNetworkId)
                    return RefusedKeyStatement(null, $"The key statement is for the roaming network '{KeyStatement.RoamingNetworkId}', not for '{RoamingNetworkId}'!");

                if (ClosedError() is String closed)
                    return RefusedKeyStatement(null, closed);

                var currentHead  = Head;
                var op           = currentHead.RoamingNetwork.Operator;

                if (op is null || op.IdentityKeys.IsEmpty)
                    return RefusedKeyStatement(null, $"The roaming network '{RoamingNetworkId}' has no operator with identity keys!");

                if (KeyStatement.RoamingNetworkOperatorId != op.Id)
                    return RefusedKeyStatement(null, $"The key statement is for the roaming network operator '{KeyStatement.RoamingNetworkOperatorId}', not for '{op.Id}'!");

                foreach (var signature in KeyStatement.Signatures)
                    if (SignatureAlgorithmError(signature.Algorithm, "a signature of the key statement") is String algorithmError)
                        return RefusedKeyStatement(null, algorithmError);

                var statementId  = KeyStatement.ContentDigest;

                if (op.KeyStatement is RoamingNetworkKeyStatement headStatement &&
                    headStatement.ContentDigest == statementId)
                {
                    return new (RoamingNetworkKeyStatementProposalStatus.AlreadyCommitted,
                                statementId,
                                headStatement,
                                Commit: currentHead.Commit);
                }

                if (KeyStatements().Any(previous => previous.ContentDigest == statementId))
                    return RefusedKeyStatement(statementId, $"The key statement '{statementId}' was stated before and superseded!");

                var at = At ?? Timestamp.Now;

                DropExpiredPendingKeyStatements(at);

                if (!TryCheckKeyStatementStructure(KeyStatement, op, at, out var structureError))
                    return DroppedKeyStatement(statementId, pendingKeyStatements.TryGetValue(statementId, out var staleWaiting) ? staleWaiting : null, structureError);

                // Every incoming signature must verify before merging with any signatures waiting already.
                if (!TryEvaluateKeyStatementSignatures(KeyStatement, op, at, checkCurrentValidityNow: false, out _, out var incomingError))
                    return RefusedKeyStatement(statementId, incomingError);

                var waiting = pendingKeyStatements.TryGetValue(statementId, out var existing) ? existing : null;

                var mergedSignatures = (waiting is null
                                            ? KeyStatement.Signatures.AsEnumerable()
                                            : waiting.Signatures.Concat(KeyStatement.Signatures.Where(sig => waiting.Signatures.All(known => known.KeyId != sig.KeyId)))).
                                           OrderBy(signature => signature.KeyId, StringComparer.Ordinal).
                                           ToArray();

                if (mergedSignatures.Length > RoamingNetworkChangeSetLimits.Default.MaxSignatures)
                    return RefusedKeyStatement(statementId, $"A key statement has at most {RoamingNetworkChangeSetLimits.Default.MaxSignatures} signatures, not {mergedSignatures.Length}!");

                var merged = KeyStatement.WithSignatures(mergedSignatures);

                if (!TryEvaluateKeyStatementSignatures(merged, op, at, checkCurrentValidityNow: true, out var missing, out var mergedError))
                    return RefusedKeyStatement(statementId, mergedError);

                var status = missing.Count == 0
                                 ? RoamingNetworkKeyStatementProposalStatus.Ready
                                 : RoamingNetworkKeyStatementProposalStatus.Pending;

                if (waiting is null)
                {
                    if (pendingKeyStatements.Count >= MaxPendingKeyStatements)
                        return RefusedKeyStatement(statementId, $"There are {pendingKeyStatements.Count} candidate key statements waiting, as many as may wait!");
                }
                else if (waiting.Signatures.Length == merged.Signatures.Length &&
                         waiting.Signatures.SequenceEqual(merged.Signatures))
                {
                    return new (status, statementId, waiting, missing);
                }

                var since = pendingKeyStatementSince.TryGetValue(statementId, out var waitingSince) ? waitingSince : at;

                try
                {
                    StoreAppend(RoamingNetworkHistoryLogEntry.ForPendingKeyStatement(merged, since));
                }
                catch (Exception e)
                {
                    RaiseStoreError("The candidate key statement can not be stored: " + e.Message, e);
                    return RefusedKeyStatement(statementId, StoreRefused("The candidate key statement"));
                }

                pendingKeyStatements     [statementId] = merged;
                pendingKeyStatementSince [statementId] = since;
                PublishPendingKeyStatements();

                var result = new RoamingNetworkKeyStatementProposalResult(status, statementId, merged, missing);

                AnnounceKeyStatement(result);

                return result;

            }

        }

        #endregion


        #region (private static) TryCheckKeyStatementStructure(KeyStatement, Operator, At, out ErrorResponse)

        private static Boolean TryCheckKeyStatementStructure(RoamingNetworkKeyStatement        KeyStatement,
                                                             RoamingNetworkOperator            Operator,
                                                             DateTimeOffset                    At,
                                                             [NotNullWhen(false)] out String?  ErrorResponse)
        {

            var proposedHolders = KeyStatement.IdentityKeys.
                                      Select (key => key.HolderOrUnnamed).
                                      Distinct(StringComparer.Ordinal).
                                      Count();

            if (KeyStatement.MinConsensus <= proposedHolders / 2 ||
                KeyStatement.MinConsensus >  proposedHolders)
            {
                ErrorResponse = $"The minConsensus {KeyStatement.MinConsensus} of the key statement must be more than half of its {proposedHolders} holder{(proposedHolders == 1 ? "" : "s")} and at most as many!";
                return false;
            }

            foreach (var key in KeyStatement.IdentityKeys)
                if (Operator.IdentityKeys.FirstOrDefault(existing => existing.Id == key.Id) is POIPublicKey existingKey &&
                    existingKey.HolderOrUnnamed != key.HolderOrUnnamed)
                {
                    ErrorResponse = $"The key '{key.Id}' of the RoamingNetworkOperator '{Operator.Id}' keeps its holder '{existingKey.Holder ?? ""}', not '{key.Holder ?? ""}'!";
                    return false;
                }

            if (KeyStatement.SignedAt > At + MaxClockSkew)
            {
                ErrorResponse = $"The key statement was signed at {KeyStatement.SignedAt.ToISO8601()}, later than now, {At.ToISO8601()}!";
                return false;
            }

            if (At > KeyStatement.ValidUntil)
            {
                ErrorResponse = $"The key statement expired at {KeyStatement.ValidUntil.ToISO8601()}!";
                return false;
            }

            if (Operator.KeyStatement is RoamingNetworkKeyStatement current &&
                (KeyStatement.SignedAt < current.SignedAt || KeyStatement.SignedAt > current.ValidUntil))
            {
                ErrorResponse = $"The key statement signed at {KeyStatement.SignedAt.ToISO8601()} does not follow the current key statement ({current.SignedAt.ToISO8601()} .. {current.ValidUntil.ToISO8601()})!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) TryEvaluateKeyStatementSignatures(KeyStatement, Operator, At, checkCurrentValidityNow, out Missing, out ErrorResponse)

        private static Boolean TryEvaluateKeyStatementSignatures(RoamingNetworkKeyStatement        KeyStatement,
                                                                 RoamingNetworkOperator            Operator,
                                                                 DateTimeOffset                    At,
                                                                 Boolean                           checkCurrentValidityNow,
                                                                 out List<String>                  Missing,
                                                                 [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Missing = [];

            var currentKeysById        = Operator.IdentityKeys.    ToDictionary(key => key.Id, StringComparer.Ordinal);
            var proposedKeysById       = KeyStatement.IdentityKeys.ToDictionary(key => key.Id, StringComparer.Ordinal);
            var currentHoldersSigned   = new HashSet<String>(StringComparer.Ordinal);
            var proposedHoldersSigned  = new HashSet<String>(StringComparer.Ordinal);
            var signedByCurrentNow     = false;

            foreach (var signature in KeyStatement.Signatures)
            {

                var inCurrent   = currentKeysById. TryGetValue(signature.KeyId, out var currentKey);
                var inProposed  = proposedKeysById.TryGetValue(signature.KeyId, out var proposedKey);

                if (!inCurrent && !inProposed)
                {
                    ErrorResponse = $"The identity key '{signature.KeyId}' is neither an identity key of the current operator '{Operator.Id}' nor named by the key statement!";
                    return false;
                }

                var verifyKey = proposedKey ?? currentKey!;

                if ((inCurrent  && !currentKey!. IsValidAt(KeyStatement.SignedAt)) ||
                    (inProposed && !proposedKey!.IsValidAt(KeyStatement.SignedAt)))
                {
                    ErrorResponse = $"The identity key '{signature.KeyId}' was not valid when the key statement was signed!";
                    return false;
                }

                if (!KeyStatement.VerifySignature(verifyKey, out var verifyError))
                {
                    ErrorResponse = $"Invalid signature by identity key '{signature.KeyId}': {verifyError}";
                    return false;
                }

                if (inCurrent)
                {
                    currentHoldersSigned.Add(currentKey!.HolderOrUnnamed);
                    if (currentKey.IsValidAt(At))
                        signedByCurrentNow = true;
                }

                if (inProposed)
                    proposedHoldersSigned.Add(proposedKey!.HolderOrUnnamed);

            }

            if (checkCurrentValidityNow && !signedByCurrentNow)
            {
                ErrorResponse = "A candidate key statement waits only once a current holder of the roaming network operator signed it with an identity key valid now!";
                return false;
            }

            if (currentHoldersSigned.Count < Operator.MinConsensus)
                Missing.Add($"Needs identity key signatures of {Operator.MinConsensus} current holder{(Operator.MinConsensus == 1 ? "" : "s")} of '{Operator.Id}' ({currentHoldersSigned.Count} signed).");

            if (proposedHoldersSigned.Count < KeyStatement.MinConsensus)
                Missing.Add($"Needs identity key signatures of {KeyStatement.MinConsensus} holder{(KeyStatement.MinConsensus == 1 ? "" : "s")} named by the key statement ({proposedHoldersSigned.Count} signed).");

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private) UpdatePendingKeyStatementsForHead(NewHead, At)

        /// <summary>
        /// Update the candidate key statements waiting when the head changed, while the history is locked: one stated by
        /// the new head is committed, and any that can no longer follow the new head is let go.
        /// </summary>
        private void UpdatePendingKeyStatementsForHead(RoamingNetworkHead  NewHead,
                                                       DateTimeOffset      At)
        {

            if (pendingKeyStatements.Count == 0)
                return;

            var op = NewHead.RoamingNetwork.Operator;

            if (op?.KeyStatement is RoamingNetworkKeyStatement headStatement &&
                pendingKeyStatements.Remove(headStatement.ContentDigest))
            {

                pendingKeyStatementSince.Remove(headStatement.ContentDigest);
                PublishPendingKeyStatements();

                if (!loading)
                    AnnounceKeyStatement(new (RoamingNetworkKeyStatementProposalStatus.Committed,
                                              headStatement.ContentDigest,
                                              headStatement,
                                              Commit: NewHead.Commit));

            }

            if (pendingKeyStatements.Count == 0)
                return;

            foreach (var (statementId, candidate) in pendingKeyStatements.ToArray())
            {

                if (op is null || op.IdentityKeys.IsEmpty)
                {
                    if (!loading)
                        DroppedKeyStatement(statementId, candidate, "The roaming network operator of the new head has no identity keys!");
                    else
                    {
                        pendingKeyStatements.    Remove(statementId);
                        pendingKeyStatementSince.Remove(statementId);
                    }
                    continue;
                }

                if (!loading &&
                    (!TryCheckKeyStatementStructure(candidate, op, At, out var error) ||
                     !TryEvaluateKeyStatementSignatures(candidate, op, At, checkCurrentValidityNow: true, out _, out error)))
                {
                    DroppedKeyStatement(statementId, candidate, error);
                }

            }

        }

        #endregion

        #region (private) DropExpiredPendingKeyStatements(At)

        private void DropExpiredPendingKeyStatements(DateTimeOffset At)
        {

            foreach (var (statementId, candidate) in pendingKeyStatements.ToArray())
            {

                if (At > candidate.ValidUntil)
                {
                    DroppedKeyStatement(statementId, candidate, $"The candidate key statement expired at {candidate.ValidUntil.ToISO8601()}!");
                    continue;
                }

                if (pendingKeyStatementSince.TryGetValue(statementId, out var since) &&
                    At - since > PendingChangeSetExpiry)
                {
                    DroppedKeyStatement(statementId, candidate, $"The candidate key statement waited since {since.ToISO8601()}, longer than a proposal may wait!");
                }

            }

        }

        #endregion

        #region (private) PendingKeyStatementLogEntries() / TakeStoredPendingKeyStatement(Entry)

        private IEnumerable<RoamingNetworkHistoryLogEntry> PendingKeyStatementLogEntries()

            => pendingKeyStatements.Select(pair => RoamingNetworkHistoryLogEntry.ForPendingKeyStatement(pair.Value,
                                                                                                        pendingKeyStatementSince.TryGetValue(pair.Key, out var since) ? since : null)).ToArray();

        private void TakeStoredPendingKeyStatement(RoamingNetworkHistoryLogEntry Entry)
        {

            if (Entry.Type == RoamingNetworkHistoryLogEntryType.PendingKeyStatementDropped)
            {
                if (Entry.StatementId is String droppedId)
                {
                    pendingKeyStatements.    Remove(droppedId);
                    pendingKeyStatementSince.Remove(droppedId);
                }
                return;
            }

            if (Entry.KeyStatement is RoamingNetworkKeyStatement keyStatement)
            {

                var statementId = keyStatement.ContentDigest;

                if (Head.RoamingNetwork.Operator?.KeyStatement?.ContentDigest == statementId)
                    return;

                var ordered = keyStatement.WithSignatures(keyStatement.Signatures.OrderBy(sig => sig.KeyId, StringComparer.Ordinal));

                pendingKeyStatements[statementId] = ordered;

                if (!pendingKeyStatementSince.ContainsKey(statementId))
                    pendingKeyStatementSince[statementId] = Entry.Since ?? Timestamp.Now;

            }

        }

        #endregion

        #region (private) DroppedKeyStatement(...) / RefusedKeyStatement(...) / AnnounceKeyStatement(...)

        private RoamingNetworkKeyStatementProposalResult DroppedKeyStatement(String                       StatementId,
                                                                             RoamingNetworkKeyStatement?  Candidate,
                                                                             String                       ErrorResponse)
        {

            var result = RefusedKeyStatement(StatementId, ErrorResponse);

            if (Candidate is not null && pendingKeyStatements.ContainsKey(StatementId))
            {

                try
                {
                    StoreAppend(RoamingNetworkHistoryLogEntry.ForPendingKeyStatementDropped(StatementId));
                    pendingKeyStatements.    Remove(StatementId);
                    pendingKeyStatementSince.Remove(StatementId);
                    PublishPendingKeyStatements();
                }
                catch (Exception e)
                {
                    RaiseStoreError("Letting a candidate key statement go can not be stored: " + e.Message, e);
                    return RefusedKeyStatement(StatementId, ErrorResponse + " " + StoreRefused("Letting it go"));
                }

                AnnounceKeyStatement(result with { KeyStatement = Candidate });

            }

            return result;

        }

        private static RoamingNetworkKeyStatementProposalResult RefusedKeyStatement(String?  StatementId,
                                                                                    String   ErrorResponse)

            => new (RoamingNetworkKeyStatementProposalStatus.Refused,
                    StatementId:    StatementId,
                    ErrorResponse:  ErrorResponse);

        private void AnnounceKeyStatement(RoamingNetworkKeyStatementProposalResult Result)
        {
            foreach (var subscriber in OnPendingKeyStatement?.GetInvocationList().Cast<OnRoamingNetworkPendingKeyStatementDelegate>() ?? [])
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

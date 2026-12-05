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
using System.Threading.Channels;

using Newtonsoft.Json.Linq;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Distributed co-signing of pending change sets, signed withdrawals, and candidate key statements of the roaming
    /// network operator across peers (SPECIFICATION.md, section 4.2).
    /// </summary>
    public sealed partial class RoamingNetworkPeer
    {

        #region Data

        private sealed record PendingChangeSetPush(RoamingNetworkChangeSet ChangeSet);
        private sealed record PendingChangeSetWithdrawalPush(RoamingNetworkChangeSetWithdrawal Withdrawal);
        private sealed record PendingKeyStatementPush(RoamingNetworkKeyStatement KeyStatement);

        private readonly ConcurrentDictionary<ChangeSet_Id, Byte>                        remotePendingChangeSetIds             = [];
        private readonly ConcurrentDictionary<(ChangeSet_Id, String KeyId), Byte>        receivedPendingSignatures             = [];
        private readonly ConcurrentDictionary<ChangeSet_Id, Byte>                        receivedWithdrawals                   = [];
        private readonly ConcurrentDictionary<(String StatementId, String KeyId), Byte>  receivedPendingKeyStatementSignatures = [];

        #endregion


        #region CoSignChangeSetAsync / AddPendingSignaturesAsync / WithdrawChangeSetAsync / ProposeKeyStatementAsync

        /// <summary>
        /// Submit a change set signed by at least one owner to wait for the missing signatures of its quorum at the other
        /// server, or to be committed once all required owners signed it (SPECIFICATION.md, section 4.2).
        /// </summary>
        public Task<JObject> CoSignChangeSetAsync(RoamingNetworkChangeSet  ChangeSet,
                                                  CancellationToken        CancellationToken   = default)

            => RequestAsync("coSignChangeSet",
                            new JObject(new JProperty(POI_API.PropertyKeys.ChangeSet, ChangeSet.ToJSON(Embedded: true))),
                            CancellationToken);

        /// <summary>
        /// Add signatures to a change set waiting at the other server (SPECIFICATION.md, section 4.2).
        /// </summary>
        public Task<JObject> AddPendingSignaturesAsync(ChangeSet_Id                                   ChangeSetId,
                                                       IEnumerable<RoamingNetworkChangeSetSignature>  Signatures,
                                                       CancellationToken                              CancellationToken   = default)

            => RequestAsync("addPendingSignatures",
                            new JObject(
                                new JProperty(POI_API.PropertyKeys.ChangeSetId,  ChangeSetId.ToString()),
                                new JProperty(POI_API.PropertyKeys.Signatures,   new JArray(Signatures.Select(signature => signature.ToJSON(Embedded: true))))
                            ),
                            CancellationToken);

        /// <summary>
        /// Withdraw a change set waiting at the other server with a signed withdrawal of one of its owners
        /// (SPECIFICATION.md, section 4.2).
        /// </summary>
        public Task<JObject> WithdrawChangeSetAsync(RoamingNetworkChangeSetWithdrawal  Withdrawal,
                                                    CancellationToken                  CancellationToken   = default)

            => RequestAsync("withdrawChangeSet",
                            new JObject(new JProperty(POI_API.PropertyKeys.Withdrawal, Withdrawal.ToJSON(Embedded: true))),
                            CancellationToken);

        /// <summary>
        /// Propose or co-sign a candidate key statement of the roaming network operator at the other server
        /// (SPECIFICATION.md, section 4.2).
        /// </summary>
        public Task<JObject> ProposeKeyStatementAsync(RoamingNetworkKeyStatement  KeyStatement,
                                                      CancellationToken           CancellationToken   = default)

            => RequestAsync("proposeKeyStatement",
                            new JObject(new JProperty(POI_API.PropertyKeys.KeyStatement, KeyStatement.ToJSON(Embedded: true))),
                            CancellationToken);

        #endregion


        #region (private) SynchronizePendingChangeSetsAsync(Connection, CancellationToken)

        /// <summary>
        /// Synchronize active withdrawals and pending change sets from the other server after commits caught up:
        /// withdrawals are applied first so a peer reconnecting after being offline does not revive a withdrawn change set.
        /// </summary>
        private async Task SynchronizePendingChangeSetsAsync(Connection         Connection,
                                                             CancellationToken  CancellationToken)
        {

            remotePendingChangeSetIds.Clear();
            receivedPendingSignatures.Clear();
            receivedWithdrawals.      Clear();

            var answer = await Connection.RequestAsync("pendingChangeSets", [], CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server tells no pending change sets: {answer.ErrorDescription}", null);
                return;
            }

            var payload = answer.GetPayloadJSON();

            foreach (var withdrawalJSON in payload?[POI_API.PropertyKeys.Withdrawals]?.OfType<JObject>() ?? [])
            {

                if (!RoamingNetworkChangeSetWithdrawal.TryParse(withdrawalJSON, out var withdrawal, out var withdrawalError))
                {
                    RaiseError("Invalid change set withdrawal: " + withdrawalError, null);
                    continue;
                }

                receivedWithdrawals.TryAdd(withdrawal.ChangeSetId, 0);

                if (options.FollowPendingChangeSets &&
                    History!.TryGetPendingChangeSet(withdrawal.ChangeSetId, out _))
                {

                    var withdrawResult = History.Withdraw(withdrawal);

                    if (withdrawResult.Status == RoamingNetworkCoSigningStatus.Refused)
                        RaiseError("The change set withdrawal of the other server can not be taken: " + withdrawResult.ErrorResponse, null);

                }

            }

            foreach (var itemJSON in payload?[POI_API.PropertyKeys.PendingChangeSets]?.OfType<JObject>() ?? [])
            {

                var changeSetJSON = itemJSON[POI_API.PropertyKeys.ChangeSet] as JObject ?? itemJSON;

                if (!RoamingNetworkChangeSet.TryParse(changeSetJSON, out var changeSet, out var changeSetError, options.ChangeSetLimits))
                {
                    RaiseError("Invalid pending change set: " + changeSetError, null);
                    continue;
                }

                remotePendingChangeSetIds.TryAdd(changeSet.Id, 0);

                foreach (var signature in changeSet.Signatures)
                    receivedPendingSignatures.TryAdd((changeSet.Id, signature.KeyId), 0);

                if (!options.FollowPendingChangeSets)
                    continue;

                if (receivedWithdrawals.ContainsKey(changeSet.Id) ||
                    History!.ActiveWithdrawals.Any(withdrawal => withdrawal.ChangeSetId == changeSet.Id))
                {
                    continue;
                }

                var result = History.CoSign(changeSet, options.VerifyChangeSetSignature);

                if (result.Status == RoamingNetworkCoSigningStatus.Refused)
                    RaiseError("The pending change set of the other server can not be taken: " + result.ErrorResponse, null);

            }

        }

        #endregion

        #region (private) SynchronizePendingKeyStatementsAsync(Connection, CancellationToken)

        /// <summary>
        /// Synchronize candidate key statements of the roaming network operator waiting for quorum signatures or ready.
        /// </summary>
        private async Task SynchronizePendingKeyStatementsAsync(Connection         Connection,
                                                                CancellationToken  CancellationToken)
        {

            receivedPendingKeyStatementSignatures.Clear();

            var answer = await Connection.RequestAsync("pendingKeyStatements", [], CancellationToken);

            if (answer.IsError)
            {
                // Older servers may not support pendingKeyStatements; follow commits without it.
                return;
            }

            foreach (var itemJSON in answer.GetPayloadJSON()?[POI_API.PropertyKeys.PendingKeyStatements]?.OfType<JObject>() ?? [])
            {

                var statementJSON = itemJSON[POI_API.PropertyKeys.KeyStatement] as JObject ?? itemJSON;

                if (!RoamingNetworkKeyStatement.TryParse(statementJSON, out var keyStatement, out var statementError))
                {
                    RaiseError("Invalid pending key statement: " + statementError, null);
                    continue;
                }

                var statementId = keyStatement.ContentDigest;

                foreach (var signature in keyStatement.Signatures)
                    receivedPendingKeyStatementSignatures.TryAdd((statementId, signature.KeyId), 0);

                if (!options.FollowPendingKeyStatements)
                    continue;

                var result = History!.ProposeKeyStatement(keyStatement);

                if (result.Status == RoamingNetworkKeyStatementProposalStatus.Refused)
                    RaiseError("The pending key statement of the other server can not be taken: " + result.ErrorResponse, null);

            }

        }

        #endregion


        #region (private) TakePendingChangeSet(Payload) / TakePendingKeyStatement(Payload)

        private void TakePendingChangeSet(JObject Payload)
        {

            var status = Payload[POI_API.PropertyKeys.Status]?.Value<String>();

            if (status == "withdrawn")
            {

                String? withdrawalError = "The withdrawal must be a JSON object!";

                if (Payload[POI_API.PropertyKeys.Withdrawal] is not JObject withdrawalJSON ||
                    !RoamingNetworkChangeSetWithdrawal.TryParse(withdrawalJSON, out var withdrawal, out withdrawalError))
                {
                    if (Payload[POI_API.PropertyKeys.Withdrawal] is not null)
                        RaiseError("Invalid change set withdrawal: " + withdrawalError, null);
                    return;
                }

                remotePendingChangeSetIds.TryRemove(withdrawal.ChangeSetId, out _);
                receivedWithdrawals.TryAdd(withdrawal.ChangeSetId, 0);

                if (History!.TryGetPendingChangeSet(withdrawal.ChangeSetId, out _))
                {

                    var withdrawResult = History.Withdraw(withdrawal);

                    if (withdrawResult.Status == RoamingNetworkCoSigningStatus.Refused)
                        RaiseError("The change set withdrawal of the other server can not be taken: " + withdrawResult.ErrorResponse, null);

                }

                return;

            }

            String? changeSetError = "The change set must be a JSON object!";

            if (Payload[POI_API.PropertyKeys.ChangeSet] is not JObject changeSetJSON ||
                !RoamingNetworkChangeSet.TryParse(changeSetJSON, out var changeSet, out changeSetError, options.ChangeSetLimits))
            {
                if (status == "pending")
                    RaiseError("Invalid pending change set: " + changeSetError, null);
                return;
            }

            foreach (var signature in changeSet.Signatures)
                receivedPendingSignatures.TryAdd((changeSet.Id, signature.KeyId), 0);

            if (status != "pending")
            {
                remotePendingChangeSetIds.TryRemove(changeSet.Id, out _);
                return;
            }

            remotePendingChangeSetIds.TryAdd(changeSet.Id, 0);

            if (receivedWithdrawals.ContainsKey(changeSet.Id))
                return;

            if (History!.ActiveWithdrawals.FirstOrDefault(withdrawal => withdrawal.ChangeSetId == changeSet.Id) is RoamingNetworkChangeSetWithdrawal localWithdrawal)
            {
                if (options.PushPendingChangeSets)
                    Volatile.Read(ref outgoing)?.Writer.TryWrite(new PendingChangeSetWithdrawalPush(localWithdrawal));
                return;
            }

            var result = History.CoSign(changeSet, options.VerifyChangeSetSignature);

            if (result.Status == RoamingNetworkCoSigningStatus.Refused)
                RaiseError("The pending change set of the other server can not be taken: " + result.ErrorResponse, null);

        }

        private void TakePendingKeyStatement(JObject Payload)
        {

            var status = Payload[POI_API.PropertyKeys.Status]?.Value<String>();

            String? statementError = "The key statement must be a JSON object!";

            if (Payload[POI_API.PropertyKeys.KeyStatement] is not JObject statementJSON ||
                !RoamingNetworkKeyStatement.TryParse(statementJSON, out var keyStatement, out statementError))
            {
                if (status is "pending" or "ready")
                    RaiseError("Invalid pending key statement: " + statementError, null);
                return;
            }

            var statementId = keyStatement.ContentDigest;

            foreach (var signature in keyStatement.Signatures)
                receivedPendingKeyStatementSignatures.TryAdd((statementId, signature.KeyId), 0);

            if (status is not ("pending" or "ready"))
                return;

            var result = History!.ProposeKeyStatement(keyStatement);

            if (result.Status == RoamingNetworkKeyStatementProposalStatus.Refused)
                RaiseError("The pending key statement of the other server can not be taken: " + result.ErrorResponse, null);

        }

        #endregion


        #region (private) PushMissingPendingChangeSets / PushMissingPendingKeyStatements / WatchCoSigning

        private void PushMissingPendingChangeSets(ChannelWriter<Object> Pushes)
        {

            var currentHistory = History!;

            foreach (var withdrawal in currentHistory.ActiveWithdrawals)
                if (remotePendingChangeSetIds.ContainsKey(withdrawal.ChangeSetId) &&
                    !receivedWithdrawals.ContainsKey(withdrawal.ChangeSetId))
                {
                    Pushes.TryWrite(new PendingChangeSetWithdrawalPush(withdrawal));
                }

            foreach (var changeSet in currentHistory.PendingChangeSets)
                if (!receivedWithdrawals.ContainsKey(changeSet.Id) &&
                    changeSet.Signatures.Any(signature => !receivedPendingSignatures.ContainsKey((changeSet.Id, signature.KeyId))))
                {
                    Pushes.TryWrite(new PendingChangeSetPush(changeSet));
                }

        }

        private void PushMissingPendingKeyStatements(ChannelWriter<Object> Pushes)
        {

            foreach (var keyStatement in History!.PendingKeyStatements)
            {

                var statementId = keyStatement.ContentDigest;

                if (keyStatement.Signatures.Any(signature => !receivedPendingKeyStatementSignatures.ContainsKey((statementId, signature.KeyId))))
                    Pushes.TryWrite(new PendingKeyStatementPush(keyStatement));

            }

        }

        private void WatchCoSigning(RoamingNetworkHistory  History,
                                    Boolean                Watch)
        {

            if (Watch)
            {
                if (options.PushPendingChangeSets)
                    History.OnPendingChangeSet    += PendingChangeSetUpdated;

                if (options.PushPendingKeyStatements)
                    History.OnPendingKeyStatement += PendingKeyStatementUpdated;
            }
            else
            {
                History.OnPendingChangeSet    -= PendingChangeSetUpdated;
                History.OnPendingKeyStatement -= PendingKeyStatementUpdated;
            }

        }

        private void PendingChangeSetUpdated(RoamingNetworkCoSigningResult Result)
        {

            if (Volatile.Read(ref outgoing) is not Channel<Object> pushes)
                return;

            if (Result.Status == RoamingNetworkCoSigningStatus.Pending &&
                Result.ChangeSet is RoamingNetworkChangeSet pending &&
                !receivedWithdrawals.ContainsKey(pending.Id) &&
                pending.Signatures.Any(signature => !receivedPendingSignatures.ContainsKey((pending.Id, signature.KeyId))))
            {
                pushes.Writer.TryWrite(new PendingChangeSetPush(pending));
            }

            else if (Result.Status == RoamingNetworkCoSigningStatus.Committed &&
                     Result.Commit is RoamingNetworkCommit commit &&
                     !receivedCommits.ContainsKey(commit.Id) &&
                     commit.ChangeSet is RoamingNetworkChangeSet committed &&
                     committed.Signatures.Any(signature => !receivedPendingSignatures.ContainsKey((committed.Id, signature.KeyId))))
            {
                // Sending the completed change set lets a peer server that accepts change set submissions (even without
                // AuthorizeCommitPush) commit the exact same deterministic Commit.Id; if it appended the commit first,
                // coSignChangeSet answers alreadyCommitted.
                pushes.Writer.TryWrite(new PendingChangeSetPush(committed));
            }

            else if (Result.Status == RoamingNetworkCoSigningStatus.Withdrawn &&
                     Result.Withdrawal is RoamingNetworkChangeSetWithdrawal withdrawal &&
                     !receivedWithdrawals.ContainsKey(withdrawal.ChangeSetId))
            {
                pushes.Writer.TryWrite(new PendingChangeSetWithdrawalPush(withdrawal));
            }

        }

        private void PendingKeyStatementUpdated(RoamingNetworkKeyStatementProposalResult Result)
        {

            if (Volatile.Read(ref outgoing) is not Channel<Object> pushes)
                return;

            if (Result.Status is RoamingNetworkKeyStatementProposalStatus.Pending or RoamingNetworkKeyStatementProposalStatus.Ready &&
                Result.KeyStatement is RoamingNetworkKeyStatement keyStatement &&
                Result.StatementId is String statementId &&
                keyStatement.Signatures.Any(signature => !receivedPendingKeyStatementSignatures.ContainsKey((statementId, signature.KeyId))))
            {
                pushes.Writer.TryWrite(new PendingKeyStatementPush(keyStatement));
            }

        }

        #endregion

        #region (private) TryPushPendingChangeSetAsync / TryPushPendingWithdrawalAsync / TryPushPendingKeyStatementAsync

        private async Task<Boolean> TryPushPendingChangeSetAsync(Connection            Connection,
                                                                 PendingChangeSetPush  Push,
                                                                 CancellationToken     CancellationToken)
        {

            foreach (var signature in Push.ChangeSet.Signatures)
                receivedPendingSignatures.TryAdd((Push.ChangeSet.Id, signature.KeyId), 0);

            var answer = await Connection.RequestAsync("coSignChangeSet",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.ChangeSet, Push.ChangeSet.ToJSON(Embedded: true))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server takes no pending change sets: {answer.ErrorDescription}", null);
                return false;
            }

            if (answer.GetPayloadJSON()?[POI_API.PropertyKeys.Status]?.Value<String>() == "pending")
                remotePendingChangeSetIds.TryAdd(Push.ChangeSet.Id, 0);

            else
                remotePendingChangeSetIds.TryRemove(Push.ChangeSet.Id, out _);

            return true;

        }

        private async Task<Boolean> TryPushPendingWithdrawalAsync(Connection                     Connection,
                                                                  PendingChangeSetWithdrawalPush Push,
                                                                  CancellationToken              CancellationToken)
        {

            receivedWithdrawals.TryAdd(Push.Withdrawal.ChangeSetId, 0);
            remotePendingChangeSetIds.TryRemove(Push.Withdrawal.ChangeSetId, out _);

            var answer = await Connection.RequestAsync("withdrawChangeSet",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.Withdrawal, Push.Withdrawal.ToJSON(Embedded: true))),
                                                       CancellationToken);

            if (answer.IsError)
            {

                // If the change set was already committed or never reached the other server, NotFound is harmless.
                if (answer.ErrorCode == POIWebSocketErrorCodes.NotFound)
                    return true;

                RaiseError($"The other server takes no change set withdrawals: {answer.ErrorDescription}", null);
                return false;

            }

            return true;

        }

        private async Task<Boolean> TryPushPendingKeyStatementAsync(Connection               Connection,
                                                                    PendingKeyStatementPush  Push,
                                                                    CancellationToken        CancellationToken)
        {

            var statementId = Push.KeyStatement.ContentDigest;

            foreach (var signature in Push.KeyStatement.Signatures)
                receivedPendingKeyStatementSignatures.TryAdd((statementId, signature.KeyId), 0);

            var answer = await Connection.RequestAsync("proposeKeyStatement",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.KeyStatement, Push.KeyStatement.ToJSON(Embedded: true))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server takes no pending key statements: {answer.ErrorDescription}", null);
                return false;
            }

            return true;

        }

        #endregion

    }

}

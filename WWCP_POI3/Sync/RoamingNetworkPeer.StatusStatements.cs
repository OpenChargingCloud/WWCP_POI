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
    /// The operational status statements of a peer (SPECIFICATION.md, section 12.6): taken from the other server, checked
    /// against this history, pushed to the other server, and fetched alongside checkpoints naming them.
    /// </summary>
    public sealed partial class RoamingNetworkPeer
    {

        #region Data

        private readonly ConcurrentDictionary<String, Byte> receivedStatusStatements = [];

        #endregion


        #region (private) SynchronizeStatusStatementsAsync / TakeStatusStatement / PushMissingStatusStatements / TryPushStatusStatementsAsync / TryGetCheckpointStatusStatementsAsync

        private async Task SynchronizeStatusStatementsAsync(Connection         Connection,
                                                            CancellationToken  CancellationToken)
        {

            var answer = await Connection.RequestAsync("statusStatements", [], CancellationToken);

            if (answer.IsError)
            {
                // A server that does not implement optional status statements yet is followed without raising an error on unknown commands.
                if (answer.ErrorCode != POIWebSocketErrorCodes.NotSupported)
                    RaiseError($"The other server tells no status statements: {answer.ErrorDescription}", null);
                return;
            }

            foreach (var statusStatementJSON in answer.GetPayloadJSON()?[POI_API.PropertyKeys.StatusStatements]?.OfType<JObject>() ?? [])
            {

                if (options.FollowStatusStatements)
                    TakeStatusStatement(statusStatementJSON);

                else if (RoamingNetworkStatusStatement.TryParse(statusStatementJSON, out var statusStatement, out _))
                    receivedStatusStatements.TryAdd(statusStatement.Digest, 0);

            }

        }

        private void TakeStatusStatement(JObject StatusStatementJSON)
        {

            if (!RoamingNetworkStatusStatement.TryParse(StatusStatementJSON, out var statusStatement, out var errorResponse))
            {
                RaiseError("Invalid status statement: " + errorResponse, null);
                return;
            }

            receivedStatusStatements.TryAdd(statusStatement.Digest, 0);

            if (History!.TryAddStatusStatement(statusStatement, out errorResponse) == POIStatusStatementResult.Refused)
                RaiseError("The status statement of the other server can not be taken: " + errorResponse, null);

        }

        private void PushMissingStatusStatements(ChannelWriter<Object> Pushes)
        {
            foreach (var statusStatement in History!.StatusStatements)
                QueueStatusStatement(statusStatement, Pushes);
        }

        private void StatusStatementTaken(RoamingNetworkStatusStatement StatusStatement)
        {
            if (Volatile.Read(ref outgoing) is Channel<Object> pushes)
                QueueStatusStatement(StatusStatement, pushes.Writer);
        }

        private void QueueStatusStatement(RoamingNetworkStatusStatement  StatusStatement,
                                          ChannelWriter<Object>          Pushes)
        {

            lock (queueLock)
            {
                if (!receivedStatusStatements.ContainsKey(StatusStatement.Digest) &&
                    queuedStatusStatements.Add(StatusStatement.Digest))
                {
                    Pushes.TryWrite(StatusStatement);
                }
            }

        }

        private async Task<Boolean> TryPushStatusStatementsAsync(Connection                                    Connection,
                                                                 IReadOnlyList<RoamingNetworkStatusStatement>  StatusStatements,
                                                                 CancellationToken                             CancellationToken)
        {

            var answer = await Connection.RequestAsync("addStatusStatements",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.StatusStatements, new JArray(StatusStatements.Select(statement => statement.ToJSON(Embedded: true))))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server takes no status statements: {answer.ErrorDescription}", null);
                return false;
            }

            foreach (var statusStatement in StatusStatements)
                receivedStatusStatements.TryAdd(statusStatement.Digest, 0);

            if (answer.GetPayloadJSON() is JObject result && result[POI_API.PropertyKeys.Refused]?.Value<Int32>() is Int32 refused && refused > 0)
                RaiseError($"The other server refused {refused} of {StatusStatements.Count} status statements: {result[POI_API.PropertyKeys.Refusals]?.First?[POI_API.PropertyKeys.Description]?.Value<String>()}", null);

            return true;

        }

        private async Task<IReadOnlyList<RoamingNetworkStatusStatement>?> TryGetCheckpointStatusStatementsAsync(Connection                Connection,
                                                                                                                RoamingNetworkCheckpoint  Checkpoint,
                                                                                                                CancellationToken         CancellationToken)
        {

            if (Checkpoint.StatusStatementsSize == 0 || !options.FollowStatusStatements)
                return null;

            var answer = await Connection.RequestAsync("checkpointStatusStatements",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.CheckpointId, Checkpoint.Id.ToString())),
                                                       CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server tells not the status statements of the checkpoint '{Checkpoint.Id}': {answer.ErrorDescription}", null);
                return null;
            }

            var statusStatements = new List<RoamingNetworkStatusStatement>();

            foreach (var statusStatementJSON in answer.GetPayloadJSON()?[POI_API.PropertyKeys.StatusStatements]?.OfType<JObject>() ?? [])
            {

                if (!RoamingNetworkStatusStatement.TryParse(statusStatementJSON, out var statusStatement, out var errorResponse))
                {
                    RaiseError($"Invalid status statement of the checkpoint '{Checkpoint.Id}': {errorResponse}", null);
                    return null;
                }

                receivedStatusStatements.TryAdd(statusStatement.Digest, 0);
                statusStatements.Add(statusStatement);

            }

            return statusStatements;

        }

        #endregion

    }

}

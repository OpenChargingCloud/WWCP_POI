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

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The optional CPO-signed operational status statements of the histories of roaming networks over HTTP and the WebSocket
    /// (SPECIFICATION.md, section 12.6).
    /// </summary>
    public partial class POI_API
    {

        #region Data

        /// <summary>
        /// The topic of new operational status statements.
        /// </summary>
        public const String StatusStatementsTopic = "statusStatements";

        #endregion


        #region (private) RegisterStatusStatementURLTemplates()

        private void RegisterStatusStatementURLTemplates()
        {

            var roamingNetworkPath   = HTTPPath.Root + "RNs/{roamingNetworkId}";
            var chargingStationPath  = roamingNetworkPath + "/CSOs/{chargingStationOperatorId}/CPs/{chargingPoolId}/CSs/{chargingStationId}";

            AddEntityHandlers(chargingStationPath + "/statusStatements",
                              request => TryGetRequestedChargingStation(request, out var chargingStation, out var errorResponse)
                                             ? StatusStatementsResponse(request, chargingStation.Id, null)
                                             : errorResponse);

            AddEntityHandlers(chargingStationPath + "/EVSEs/{evseId}/statusStatements",
                              request => TryGetRequestedEVSE(request, out var evse, out var errorResponse)
                                             ? StatusStatementsResponse(request, null, evse.Id)
                                             : errorResponse);

            AddEntityHandlers(roamingNetworkPath + "/CSs/{id}/statusStatements",
                              request => ChargingStation_Id.TryParse(request.ParsedURLParameters.ElementAtOrDefault(1) ?? "", out var chargingStationId)
                                             ? StatusStatementsResponse(request, chargingStationId, null)
                                             : EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid charging station identification!"));

            AddEntityHandlers(roamingNetworkPath + "/EVSEs/{id}/statusStatements",
                              request => EVSE_Id.TryParse(request.ParsedURLParameters.ElementAtOrDefault(1) ?? "", out var evseId)
                                             ? StatusStatementsResponse(request, null, evseId)
                                             : EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid EVSE identification!"));

        }

        #endregion

        #region (private) RegisterHistoryStatusStatementURLTemplates(History)

        private void RegisterHistoryStatusStatementURLTemplates(HTTPPath History)
        {

            AddHandler(History + "/statusStatements",
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => Task.FromResult(

                           !TryGetHistory(request, out var roamingNetworkHistory, out var errorResponse)
                               ? errorResponse
                               : JSONResponse(request, HTTPStatusCode.OK, StatusStatementsJSON(roamingNetworkHistory.StatusStatements))

                       ));

            AddReadPreflight(History + "/statusStatements", HTTPMethod.POST);

            AddHandler(History + "/statusStatements",
                       HTTPMethod:    HTTPMethod.POST,
                       HTTPDelegate:  Changes(SubmitStatusStatements));

            AddHandler(History + "/checkpoints/{checkpointId}/statusStatements",
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => Task.FromResult(

                           !TryGetCheckpoint(request, out var roamingNetworkHistory, out var checkpoint, out var errorResponse)
                               ? errorResponse

                               : roamingNetworkHistory.StatusStatementsOf(checkpoint.Id) is IReadOnlyList<RoamingNetworkStatusStatement> statusStatements
                                     ? JSONResponse(request, HTTPStatusCode.OK, CheckpointStatusStatementsJSON(checkpoint.Id, statusStatements))
                                     : ErrorResponse(request,
                                                     HTTPStatusCode.NotFound,
                                                     checkpoint.StatusStatementsSize == 0
                                                         ? $"The checkpoint '{checkpoint.Id}' names no status statements!"
                                                         : $"The status statements of the checkpoint '{checkpoint.Id}' are not held here!")

                       ));

            AddReadPreflight(History + "/checkpoints/{checkpointId}/statusStatements");

            AddHandler(History + "/checkpoints/{checkpointId}/statusStatements/{digest}/proof",
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => Task.FromResult(

                           !TryGetCheckpoint(request, out var roamingNetworkHistory, out var checkpoint, out var errorResponse)
                               ? errorResponse

                               : request.ParsedURLParameters.Length < 3
                                     ? ErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid digest of a status statement!")

                                     : roamingNetworkHistory.TryGetStatusStatementProof(checkpoint.Id, request.ParsedURLParameters[2], out var proof, out var proofError)
                                           ? JSONResponse(request, HTTPStatusCode.OK, proof.ToJSON())
                                           : ErrorResponse(request, HTTPStatusCode.NotFound, proofError)

                       ));

            AddReadPreflight(History + "/checkpoints/{checkpointId}/statusStatements/{digest}/proof");

        }

        #endregion


        #region (private) StatusStatementsResponse / SubmitStatusStatements / AddStatusStatements

        private HTTPResponse StatusStatementsResponse(HTTPRequest          Request,
                                                      ChargingStation_Id?  ChargingStationId,
                                                      EVSE_Id?             EVSEId)
        {

            if (!TryGetRequestedRoamingNetwork(Request, out var roamingNetwork, out var errorResponse))
                return errorResponse;

            if (!roamingNetworkHistories.TryGetValue(roamingNetwork.Id, out var history))
                return EntityErrorResponse(Request, HTTPStatusCode.NotFound, $"The roaming network '{roamingNetwork.Id}' has no status statements here!");

            return EntityResponse(Request,
                                  StatusStatementsJSON(ChargingStationId.HasValue
                                                           ? history.StatusStatementsOf(ChargingStationId.Value)
                                                           : history.StatusStatementsOf(EVSEId!.Value)));

        }

        private HTTPResponse SubmitStatusStatements(HTTPRequest Request)
        {

            if (!TryGetHistory(Request, out var history, out var errorResponse))
                return errorResponse;

            if (!TryReadBody(Request, out var json) || json[PropertyKeys.StatusStatements] is not JArray statusStatementsJSON)
                return ErrorResponse(Request, HTTPStatusCode.BadRequest, "The request must contain { statusStatements: [ … ] }!");

            if (!TryParseStatusStatements(statusStatementsJSON, out var statusStatements, out var parseError))
                return ErrorResponse(Request, HTTPStatusCode.BadRequest, parseError);

            var answer = AddStatusStatements(history, statusStatements);

            return JSONResponse(Request,
                                answer[PropertyKeys.Refused]?.Value<UInt32>() > 0 ? HTTPStatusCode.UnprocessableEntity : HTTPStatusCode.OK,
                                answer);

        }

        /// <summary>
        /// Take the given operational status statements of another server, in their order, each checked against the head of
        /// the given history and following the current one of its entity.
        /// </summary>
        public JObject AddStatusStatements(RoamingNetworkHistory                       History,
                                           IEnumerable<RoamingNetworkStatusStatement>  StatusStatements)
        {

            UInt32 taken = 0, known = 0, outdated = 0, index = 0;

            var refusals = new JArray();

            foreach (var statusStatement in StatusStatements)
            {

                switch (History.TryAddStatusStatement(statusStatement, out var errorResponse, TimeProvider.GetUtcNow()))
                {

                    case POIStatusStatementResult.Taken:     taken++;     break;
                    case POIStatusStatementResult.Known:     known++;     break;
                    case POIStatusStatementResult.Outdated:  outdated++;  break;

                    default:
                        refusals.Add(new JObject(
                                         new JProperty(PropertyKeys.Index,        index),
                                         new JProperty(PropertyKeys.Description,  errorResponse)
                                     ));
                        break;

                }

                index++;

            }

            return new JObject(
                       new JProperty(PropertyKeys.Taken,     taken),
                       new JProperty(PropertyKeys.Known,     known),
                       new JProperty(PropertyKeys.Outdated,  outdated),
                       new JProperty(PropertyKeys.Refused,   refusals.Count),
                       new JProperty(PropertyKeys.Refusals,  refusals)
                   );

        }

        #endregion


        #region (private) AddStatusStatementCommands / ConnectStatusStatements

        private void AddStatusStatementCommands(POIWebSocketServer     WebSocketServer,
                                                RoamingNetworkHistory  History)
        {

            WebSocketServer.AddCommand("statusStatements", request => {

                if (request.Payload[PropertyKeys.ChargingStationId] is JToken chargingStationIdJSON)
                    return Task.FromResult(
                               chargingStationIdJSON.Type != JTokenType.String || !ChargingStation_Id.TryParse(chargingStationIdJSON.Value<String>() ?? "", out var chargingStationId)
                                   ? request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid charging station identification!")
                                   : request.Respond(StatusStatementsJSON(History.StatusStatementsOf(chargingStationId)))
                           );

                if (request.Payload[PropertyKeys.EVSEId] is JToken evseIdJSON)
                    return Task.FromResult(
                               evseIdJSON.Type != JTokenType.String || !EVSE_Id.TryParse(evseIdJSON.Value<String>() ?? "", out var evseId)
                                   ? request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid EVSE identification!")
                                   : request.Respond(StatusStatementsJSON(History.StatusStatementsOf(evseId)))
                           );

                return Task.FromResult(request.Respond(StatusStatementsJSON(History.StatusStatements)));

            });

            WebSocketServer.AddCommand("addStatusStatements", request => {

                if (request.Payload[PropertyKeys.StatusStatements] is not JArray statusStatementsJSON ||
                    !TryParseStatusStatements(statusStatementsJSON, out var statusStatements, out _))
                {
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "The request must contain { statusStatements: [ … ] }!"));
                }

                return Task.FromResult(request.Respond(AddStatusStatements(History, statusStatements)));

            });

            WebSocketServer.AddCommand("checkpointStatusStatements", request =>

                Task.FromResult(

                    !RoamingNetworkCheckpoint_Id.TryParse(request.Payload[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var checkpointId)
                        ? request.Error(POIWebSocketErrorCodes.FormatViolation, "Missing or invalid checkpoint identification!")

                        : History.StatusStatementsOf(checkpointId) is IReadOnlyList<RoamingNetworkStatusStatement> statusStatements
                              ? request.Respond(CheckpointStatusStatementsJSON(checkpointId, statusStatements))
                              : request.Error(POIWebSocketErrorCodes.NotFound, $"The status statements of the checkpoint '{checkpointId}' are not held here!")

                )

            );

            WebSocketServer.AddCommand("statusStatementProof", request =>

                Task.FromResult(

                    !RoamingNetworkCheckpoint_Id.TryParse(request.Payload[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var checkpointId) ||
                    request.Payload[PropertyKeys.Digest]?.Type != JTokenType.String
                        ? request.Error(POIWebSocketErrorCodes.FormatViolation, "The request must name a checkpointId and the digest of a status statement!")

                        : History.TryGetStatusStatementProof(checkpointId, request.Payload[PropertyKeys.Digest]!.Value<String>()!, out var proof, out var proofError)
                              ? request.Respond(proof.ToJSON())
                              : request.Error(POIWebSocketErrorCodes.NotFound, proofError)

                )

            );

            WebSocketServer.AddTopic(new POIWebSocketTopic(StatusStatementsTopic,
                                                           "statusStatement",
                                                           "Every operational status statement the history takes: an operational status signed by the charging station operator of its entity."));

        }

        private static Action ConnectStatusStatements(RoamingNetworkHistory  History,
                                                      POIWebSocketServer     WebSocketServer)
        {

            OnRoamingNetworkStatusStatementDelegate onStatusStatement = statusStatement =>
                WebSocketServer.Push(StatusStatementsTopic, statusStatement.ToJSON());

            History.OnStatusStatement += onStatusStatement;

            return () => History.OnStatusStatement -= onStatusStatement;

        }

        #endregion


        #region (private static) JSON Helpers

        private static JObject StatusStatementsJSON(IEnumerable<RoamingNetworkStatusStatement> StatusStatements)
            => new (new JProperty(PropertyKeys.StatusStatements, new JArray(StatusStatements.Select(statement => statement.ToJSON(Embedded: true)))));

        private static JObject CheckpointStatusStatementsJSON(RoamingNetworkCheckpoint_Id                 CheckpointId,
                                                              IEnumerable<RoamingNetworkStatusStatement>  StatusStatements)
            => new (new JProperty(PropertyKeys.CheckpointId,      CheckpointId.ToString()),
                    new JProperty(PropertyKeys.StatusStatements,  new JArray(StatusStatements.Select(statement => statement.ToJSON(Embedded: true)))));

        private static Boolean TryParseStatusStatements(JArray                                              JSON,
                                                        out IReadOnlyList<RoamingNetworkStatusStatement>    StatusStatements,
                                                        [NotNullWhen(false)] out String?                    ErrorResponse)
        {

            var statusStatements = new List<RoamingNetworkStatusStatement>();
            StatusStatements = statusStatements;

            foreach (var statusStatementJSON in JSON)
            {

                if (statusStatementJSON is not JObject statusStatementObject)
                {
                    ErrorResponse = $"Invalid status statement {statusStatements.Count}: it must be a JSON object!";
                    return false;
                }

                if (!RoamingNetworkStatusStatement.TryParse(statusStatementObject, out var statusStatement, out var statusStatementError))
                {
                    ErrorResponse = $"Invalid status statement {statusStatements.Count}: {statusStatementError}";
                    return false;
                }

                statusStatements.Add(statusStatement);

            }

            ErrorResponse = null;
            return true;

        }

        private static Boolean TryParseCheckpointStatusStatements(JToken?                                                                                   JSON,
                                                                  out IReadOnlyDictionary<RoamingNetworkCheckpoint_Id, IReadOnlyList<RoamingNetworkStatusStatement>>  StatusStatements,
                                                                  [NotNullWhen(false)] out String?                                                          ErrorResponse)
        {

            var statusStatements = new Dictionary<RoamingNetworkCheckpoint_Id, IReadOnlyList<RoamingNetworkStatusStatement>>();
            StatusStatements = statusStatements;

            if (JSON is null)
            {
                ErrorResponse = null;
                return true;
            }

            if (JSON is not JArray array)
            {
                ErrorResponse = "The status statements of checkpoints must be [ { checkpointId, statusStatements: [ … ] }, … ]!";
                return false;
            }

            foreach (var entry in array)
            {

                if (entry is not JObject entryObject ||
                    !RoamingNetworkCheckpoint_Id.TryParse(entryObject[PropertyKeys.CheckpointId]?.Value<String>() ?? "", out var checkpointId) ||
                    entryObject[PropertyKeys.StatusStatements] is not JArray statusStatementsJSON)
                {
                    ErrorResponse = "The status statements of checkpoints must be [ { checkpointId, statusStatements: [ … ] }, … ]!";
                    return false;
                }

                if (!TryParseStatusStatements(statusStatementsJSON, out var ofCheckpoint, out ErrorResponse))
                    return false;

                statusStatements[checkpointId] = ofCheckpoint;

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

    }

}

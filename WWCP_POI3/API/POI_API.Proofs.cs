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
    /// The attestations of the heads of roaming networks and the proofs of their charging stations over HTTP and the
    /// WebSocket (SPECIFICATION.md, sections 8.4 and 8.5): a driver's app gets one small document with everything the
    /// roaming network says about a charging station, and checks it offline against an attestation of a key it trusts.
    /// </summary>
    /// <remarks>
    /// GET ~/RNs/{RN_Id}/attestations                                               the attestations of the head valid now
    /// GET ~/RNs/{RN_Id}/keyStatement                                               the key statement of the operator of the head
    /// GET ~/RNs/{RN_Id}/trustAnchor                                                what an app pins: { roamingNetworkId, identityKeyIds, uri }
    /// GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/proof                 the proof of a charging station of the head,
    ///                                                                              ?hashAlgorithm= one of the network's, its first by default
    /// GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/EVSEs/{EVSE_Id}/proof the proof of the charging station of an EVSE
    /// GET ~/RNs/{RN_Id}/CSs/{CS_Id}/proof, ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/proof        the same, found by the identification alone
    ///
    /// WebSocket actions: attestations {}, addAttestations { attestations: [ … ] }, chargingStationProof { chargingStationId |
    /// EVSEId, hashAlgorithm? }; topic: attestations (action attestation), every attestation the history takes.
    /// </remarks>
    public partial class POI_API
    {

        #region Data

        /// <summary>
        /// The topic of new attestations.
        /// </summary>
        public const String AttestationsTopic = "attestations";

        #endregion

        #region Properties

        /// <summary>
        /// Verifies the attestations other servers send (addAttestations) with trusted keys, e.g. those of another holder
        /// of the keys of the roaming network operator, so that a head is attested by as many holders as its quorum
        /// requires (SPECIFICATION.md, section 8.5). Without it, they are refused.
        /// </summary>
        public VerifyAttestationDelegate?  VerifyAttestation    { get; set; }

        #endregion


        #region (private) RegisterProofURLTemplates()

        private void RegisterProofURLTemplates()
        {

            var roamingNetworkPath   = HTTPPath.Root + "RNs/{roamingNetworkId}";
            var chargingStationPath  = roamingNetworkPath + "/CSOs/{chargingStationOperatorId}/CPs/{chargingPoolId}/CSs/{chargingStationId}";

            #region GET ~/RNs/{RN_Id}/attestations

            AddEntityHandlers(roamingNetworkPath + "/attestations",
                              request => TryGetRequestedRoamingNetwork(request, out var roamingNetwork, out var errorResponse)
                                             ? EntityResponse(request,
                                                              new JObject(
                                                                  new JProperty(PropertyKeys.Attestations,
                                                                                new JArray((roamingNetworkHistories.TryGetValue(roamingNetwork.Id, out var history)
                                                                                                ? history.CurrentAttestations(TimeProvider.GetUtcNow())
                                                                                                : []).Select(attestation => attestation.ToJSON(Embedded: true))))
                                                              ))
                                             : errorResponse);

            #endregion

            #region GET ~/RNs/{RN_Id}/keyStatement

            AddEntityHandlers(roamingNetworkPath + "/keyStatement",
                              request => !TryGetRequestedRoamingNetwork(request, out var roamingNetwork, out var errorResponse)
                                             ? errorResponse
                                             : roamingNetwork.Operator?.KeyStatement is RoamingNetworkKeyStatement keyStatement
                                                   ? EntityResponse(request, keyStatement.ToJSON(Embedded: true))
                                                   : EntityErrorResponse(request, HTTPStatusCode.NotFound, $"The operator of the roaming network '{roamingNetwork.Id}' states no keys!"));

            #endregion

            #region GET ~/RNs/{RN_Id}/keyStatements

            // The key statements of its operator one after the other, the oldest this server knows of first, the one of
            // the head last: merged across closed and active epochs and retained across compactions
            // (RoamingNetworkKeyStatement.TryVerifyChain; SPECIFICATION.md, sections 8.6, 8.8 point 9, 10.6 and 11.4).
            AddEntityHandlers(roamingNetworkPath + "/keyStatements",
                              request => {

                                  if (!TryGetRequestedRoamingNetwork(request, out var roamingNetwork, out var errorResponse))
                                      return errorResponse;

                                  var maxCount = RoamingNetworkHistory.DefaultMaxKeyStatements;
                                  if (request.QueryString.GetString("maxCount") is String mcText)
                                  {
                                      if (!Int32.TryParse(mcText, out maxCount) || maxCount < 0 || maxCount > 10_000)
                                          return EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid maxCount query parameter!");
                                  }

                                  var epochs = EpochsOf(roamingNetwork.Id);
                                  var merged = epochs.Count > 0
                                                   ? RoamingNetworkHistory.MergeKeyStatements(epochs.Select(h => h.KeyStatements(MaxCount: 0)), maxCount)
                                                   : roamingNetwork.Operator?.KeyStatement is RoamingNetworkKeyStatement keyStatement
                                                         ? (IReadOnlyList<RoamingNetworkKeyStatement>) [ keyStatement ]
                                                         : [];

                                  return EntityResponse(request,
                                                        new JObject(
                                                            new JProperty(PropertyKeys.KeyStatements,
                                                                          new JArray(merged.Select(statement => statement.ToJSON(Embedded: true))))
                                                        ));

                              });

            #endregion

            #region GET ~/RNs/{RN_Id}/trustAnchor

            // What an app pins, for a QR code: the roaming network as this request names it, the identity keys of its
            // operator and its minConsensus, with the name and description of the network;
            // as a URI and as the Base45 of its CBOR. Over https, unless the request is one of this machine.
            AddEntityHandlers(roamingNetworkPath + "/trustAnchor",
                              request => {

                                  if (!TryGetRequestedRoamingNetwork(request, out var roamingNetwork, out var errorResponse))
                                      return errorResponse;

                                  if (roamingNetwork.Operator is null || roamingNetwork.Operator.IdentityKeys.IsEmpty)
                                      return EntityErrorResponse(request, HTTPStatusCode.NotFound, $"The roaming network '{roamingNetwork.Id}' has no operator with identity keys!");

                                  var host          = request.Host;
                                  var local         = host.Name is "localhost" or "127.0.0.1" or "[::1]" or "::1";
                                  var path          = request.Path.ToString();

                                  // As the roaming network writes it, also where the request does so in another case.
                                  var writtenId     = Uri.EscapeDataString(roamingNetwork.Id.ToString());
                                  var requested     = PublicURL.HasValue
                                                          ? URL.Parse($"{PublicURL.Value.ToString().TrimEnd('/')}/RNs/{writtenId}")
                                                          : URL.Parse($"{(local ? "http" : "https")}://{host}{path[..path.LastIndexOf("/RNs/", StringComparison.Ordinal)]}/RNs/{writtenId}");

                                  // The roaming network as this request names it first, then where it names its other copies.
                                  var trustAnchor   = new RoamingNetworkTrustAnchor(roamingNetwork.Id,
                                                                                    [ requested, .. roamingNetwork.URLs.Where(url => !String.Equals(url.ToString(), requested.ToString(), StringComparison.Ordinal)) ],
                                                                                    roamingNetwork.Operator.IdentityKeys.GroupBy(identityKey => identityKey.HolderOrUnnamed, StringComparer.Ordinal).
                                                                                                                         Select (holder      => holder.Select(identityKey => identityKey.Id)),
                                                                                    roamingNetwork.Operator.MinConsensus,
                                                                                    roamingNetwork.Name,
                                                                                    roamingNetwork.Description);

                                  return EntityResponse(request,
                                                        new JObject(
                                                            new JProperty(PropertyKeys.RoamingNetworkId,  roamingNetwork.Id.ToString()),
                                                            new JProperty(PropertyKeys.IdentityKeyIds,    trustAnchor.KeysJSON()),
                                                            new JProperty(PropertyKeys.MinConsensus,      trustAnchor.MinConsensus),
                                                            new JProperty(PropertyKeys.URI,               trustAnchor.ToURL()),
                                                            new JProperty(PropertyKeys.QRCode,            trustAnchor.ToQRCode()),
                                                            new JProperty(PropertyKeys.TrustAnchor,       trustAnchor.ToJSON())
                                                        ));

                              });

            #endregion

            #region GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/proof

            AddEntityHandlers(chargingStationPath + "/proof",
                              request => TryGetRequestedChargingStation(request, out var chargingStation, out var errorResponse)
                                             ? ProofResponse(request, chargingStation.Id, null)
                                             : errorResponse);

            #endregion

            #region GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/EVSEs/{EVSE_Id}/proof

            AddEntityHandlers(chargingStationPath + "/EVSEs/{evseId}/proof",
                              request => TryGetRequestedEVSE(request, out var evse, out var errorResponse)
                                             ? ProofResponse(request, null, evse.Id)
                                             : errorResponse);

            #endregion

            #region GET ~/RNs/{RN_Id}/CSs/{CS_Id}/proof

            AddEntityHandlers(roamingNetworkPath + "/CSs/{id}/proof",
                              request => ChargingStation_Id.TryParse(request.ParsedURLParameters.ElementAtOrDefault(1) ?? "", out var chargingStationId)
                                             ? ProofResponse(request, chargingStationId, null)
                                             : EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid charging station identification!"));

            #endregion

            #region GET ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/proof

            AddEntityHandlers(roamingNetworkPath + "/EVSEs/{id}/proof",
                              request => EVSE_Id.TryParse(request.ParsedURLParameters.ElementAtOrDefault(1) ?? "", out var evseId)
                                             ? ProofResponse(request, null, evseId)
                                             : EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid EVSE identification!"));

            #endregion

            #region GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/EVSEs/{EVSE_Id}/offerProof

            AddEntityHandlers(chargingStationPath + "/EVSEs/{evseId}/offerProof",
                              request => TryGetRequestedEVSE(request, out var evse, out var errorResponse)
                                             ? OfferProofResponse(request, evse.Id)
                                             : errorResponse);

            #endregion

            #region GET ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/offerProof

            AddEntityHandlers(roamingNetworkPath + "/EVSEs/{id}/offerProof",
                              request => EVSE_Id.TryParse(request.ParsedURLParameters.ElementAtOrDefault(1) ?? "", out var evseId)
                                             ? OfferProofResponse(request, evseId)
                                             : EntityErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid EVSE identification!"));

            #endregion

            #region GET ~/RNs/{RN_Id}/absenceProof

            AddEntityHandlers(roamingNetworkPath + "/absenceProof",
                              AbsenceProofResponse);

            #endregion

        }

        #endregion

        #region (private) ProofResponse(Request, ChargingStationId, EVSEId)

        /// <summary>
        /// The proof of the given charging station, or of the one of the given EVSE, of the requested roaming network, with
        /// the tree of the hash algorithm the request names, in JSON or in CBOR.
        /// </summary>
        private HTTPResponse ProofResponse(HTTPRequest          Request,
                                           ChargingStation_Id?  ChargingStationId,
                                           EVSE_Id?             EVSEId)
        {

            if (!TryGetRequestedRoamingNetwork(Request, out var roamingNetwork, out var errorResponse))
                return errorResponse;

            ETagHashAlgorithm? hashAlgorithm = null;

            if (Request.QueryString.GetString("hashAlgorithm") is String hashAlgorithmText)
            {

                if (!ETagHashAlgorithmExtensions.TryParse(hashAlgorithmText, out var parsed) || !roamingNetwork.TreeHashAlgorithms.Contains(parsed))
                    return EntityErrorResponse(Request,
                                               HTTPStatusCode.BadRequest,
                                               $"The roaming network '{roamingNetwork.Id}' has no tree of '{hashAlgorithmText}', but of {String.Join(", ", roamingNetwork.TreeHashAlgorithms.Select(algorithm => algorithm.ToText()))}!");

                hashAlgorithm = parsed;

            }

            List<ConformityAssessmentBody_Id>? requestedBodies = null;

            if (Request.QueryString.GetString("conformityAssessmentBodyIds") is String bodyIdsText)
            {

                requestedBodies = [];

                foreach (var item in bodyIdsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!ConformityAssessmentBody_Id.TryParse(item, out var bodyId))
                        return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, $"Invalid conformity assessment body identification '{item}'!");

                    requestedBodies.Add(bodyId);
                }

            }

            List<CalibrationLaboratory_Id>? requestedLaboratories = null;

            if (Request.QueryString.GetString("calibrationLaboratoryIds") is String laboratoryIdsText)
            {

                requestedLaboratories = [];

                foreach (var item in laboratoryIdsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!CalibrationLaboratory_Id.TryParse(item, out var laboratoryId))
                        return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, $"Invalid calibration laboratory identification '{item}'!");

                    requestedLaboratories.Add(laboratoryId);
                }

            }

            return TryGetProof(roamingNetwork, ChargingStationId, EVSEId, hashAlgorithm, requestedBodies, requestedLaboratories, out var proof, out var proofError)
                       ? EntityResponse(Request, proof.ToJSON())
                       : EntityErrorResponse(Request, HTTPStatusCode.NotFound, proofError);

        }

        #endregion

        #region (private) TryGetProof(RoamingNetwork, ChargingStationId, EVSEId, HashAlgorithm, out Proof, out ErrorResponse)

        /// <summary>
        /// The proof of the given charging station, or of the one of the given EVSE: of the head of the history of the given
        /// roaming network, for its attestations, or of the roaming network itself when it has no history here.
        /// </summary>
        private Boolean TryGetProof(RoamingNetwork                                 RoamingNetwork,
                                    ChargingStation_Id?                            ChargingStationId,
                                    EVSE_Id?                                       EVSEId,
                                    ETagHashAlgorithm?                             HashAlgorithm,
                                    IEnumerable<ConformityAssessmentBody_Id>?      ConformityAssessmentBodyIds,
                                    IEnumerable<CalibrationLaboratory_Id>?         CalibrationLaboratoryIds,
                                    [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                    [NotNullWhen(false)] out String?               ErrorResponse)
        {

            if (roamingNetworkHistories.TryGetValue(RoamingNetwork.Id, out var history))
                return ChargingStationId.HasValue
                           ? history.TryGetChargingStationProof(ChargingStationId.Value, out Proof, out ErrorResponse, HashAlgorithm, TimeProvider.GetUtcNow(), ConformityAssessmentBodyIds, CalibrationLaboratoryIds)
                           : history.TryGetChargingStationProof(EVSEId!.Value,           out Proof, out ErrorResponse, HashAlgorithm, TimeProvider.GetUtcNow(), ConformityAssessmentBodyIds, CalibrationLaboratoryIds);

            var tree = RoamingNetwork.EffectiveTree(HashAlgorithm ?? RoamingNetwork.TreeHashAlgorithms[0]);

            return ChargingStationId.HasValue
                       ? tree.TryGetChargingStationProof(ChargingStationId.Value, out Proof, out ErrorResponse, ConformityAssessmentBodyIds: ConformityAssessmentBodyIds, CalibrationLaboratoryIds: CalibrationLaboratoryIds)
                       : tree.TryGetChargingStationProof(EVSEId!.Value,           out Proof, out ErrorResponse, ConformityAssessmentBodyIds: ConformityAssessmentBodyIds, CalibrationLaboratoryIds: CalibrationLaboratoryIds);

        }

        #endregion

        #region (private) OfferProofResponse(Request, EVSEId)

        /// <summary>
        /// The offer proof of the given EVSE of the requested roaming network, optionally including the offers of an
        /// e-mobility provider (?eMobilityProviderId=), with the tree of the hash algorithm the request names, in JSON or in
        /// CBOR.
        /// </summary>
        private HTTPResponse OfferProofResponse(HTTPRequest  Request,
                                                EVSE_Id      EVSEId)
        {

            if (!TryGetRequestedRoamingNetwork(Request, out var roamingNetwork, out var errorResponse))
                return errorResponse;

            EMobilityProvider_Id? providerId = null;

            if (Request.QueryString.GetString(PropertyKeys.EMobilityProviderId) is String providerText)
            {

                if (!EMobilityProvider_Id.TryParse(providerText, out var parsedProviderId))
                    return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, $"Invalid e-mobility provider identification '{providerText}'!");

                providerId = parsedProviderId;

            }

            ETagHashAlgorithm? hashAlgorithm = null;

            if (Request.QueryString.GetString(PropertyKeys.HashAlgorithm) is String hashAlgorithmText)
            {

                if (!ETagHashAlgorithmExtensions.TryParse(hashAlgorithmText, out var parsed) || !roamingNetwork.TreeHashAlgorithms.Contains(parsed))
                    return EntityErrorResponse(Request,
                                               HTTPStatusCode.BadRequest,
                                               $"The roaming network '{roamingNetwork.Id}' has no tree of '{hashAlgorithmText}', but of {String.Join(", ", roamingNetwork.TreeHashAlgorithms.Select(algorithm => algorithm.ToText()))}!");

                hashAlgorithm = parsed;

            }

            return TryGetOfferProof(roamingNetwork, EVSEId, providerId, hashAlgorithm, out var proof, out var proofError)
                       ? EntityResponse(Request, proof.ToJSON())
                       : EntityErrorResponse(Request, HTTPStatusCode.NotFound, proofError);

        }

        private HTTPResponse AbsenceProofResponse(HTTPRequest Request)
        {

            if (!TryGetRequestedRoamingNetwork(Request, out var roamingNetwork, out var errorResponse))
                return errorResponse;

            var childArray = Request.QueryString.GetString("childArray")?.Trim();
            var targetRaw  = Request.QueryString.GetString("targetId");

            if (String.IsNullOrEmpty(childArray) || String.IsNullOrEmpty(targetRaw))
                return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, "Query parameters 'childArray' and 'targetId' are required!");

            var targetIds = targetRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var pathSteps = new List<AbsencePathStep>();
            if (Request.QueryString.GetString("path") is String pathRaw && pathRaw.Trim().Length > 0)
            {
                foreach (var seg in pathRaw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var colon = seg.IndexOf(':');
                    if (colon <= 0 || colon == seg.Length - 1)
                        return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, "Invalid 'path' segment; expected 'childArray:id/...'!");
                    pathSteps.Add(new AbsencePathStep(seg[..colon], seg[(colon + 1)..]));
                }
            }

            ETagHashAlgorithm? hashAlgorithm = null;
            if (Request.QueryString.GetString(PropertyKeys.HashAlgorithm) is String hashAlgorithmText)
            {
                if (!ETagHashAlgorithmExtensions.TryParse(hashAlgorithmText, out var parsed) || !roamingNetwork.TreeHashAlgorithms.Contains(parsed))
                    return EntityErrorResponse(Request, HTTPStatusCode.BadRequest, $"Unsupported hashAlgorithm '{hashAlgorithmText}'!");
                hashAlgorithm = parsed;
            }

            Boolean ok;
            RoamingNetworkProof? proof;
            String? proofError;

            if (roamingNetworkHistories.TryGetValue(roamingNetwork.Id, out var history))
            {
                ok = history.TryGetAbsenceProof(pathSteps, childArray, targetIds, out proof, out proofError, hashAlgorithm, TimeProvider.GetUtcNow());
            }
            else
            {
                var tree = roamingNetwork.EffectiveTree(hashAlgorithm ?? roamingNetwork.TreeHashAlgorithms[0]);
                ok = tree.TryGetAbsenceProof(pathSteps, childArray, targetIds, out proof, out proofError);
            }

            return ok && proof is not null
                       ? EntityResponse(Request, proof.ToJSON())
                       : EntityErrorResponse(Request, HTTPStatusCode.BadRequest, proofError);

        }

        #endregion

        #region (private) TryGetOfferProof(RoamingNetwork, EVSEId, EMobilityProviderId, HashAlgorithm, out Proof, out ErrorResponse)

        private Boolean TryGetOfferProof(RoamingNetwork                                 RoamingNetwork,
                                         EVSE_Id                                        EVSEId,
                                         EMobilityProvider_Id?                          EMobilityProviderId,
                                         ETagHashAlgorithm?                             HashAlgorithm,
                                         [NotNullWhen(true)]  out RoamingNetworkProof?  Proof,
                                         [NotNullWhen(false)] out String?               ErrorResponse)
        {

            if (roamingNetworkHistories.TryGetValue(RoamingNetwork.Id, out var history))
                return history.TryGetOfferProof(EVSEId, out Proof, out ErrorResponse, EMobilityProviderId, HashAlgorithm, TimeProvider.GetUtcNow());

            var tree = RoamingNetwork.EffectiveTree(HashAlgorithm ?? RoamingNetwork.TreeHashAlgorithms[0]);

            return tree.TryGetOfferProof(EVSEId, out Proof, out ErrorResponse, EMobilityProviderId);

        }

        #endregion


        #region (private) AddProofCommands(WebSocketServer, History)

        /// <summary>
        /// The actions and the topic of attestations and proofs of the WebSocket of the given history.
        /// </summary>
        private void AddProofCommands(POIWebSocketServer     WebSocketServer,
                                      RoamingNetworkHistory  History)
        {

            WebSocketServer.AddCommand("attestations", request =>

                Task.FromResult(
                    request.Respond(new JObject(
                                        new JProperty(PropertyKeys.Attestations, new JArray(History.CurrentAttestations(TimeProvider.GetUtcNow()).Select(attestation => attestation.ToJSON(Embedded: true))))
                                    ))
                )

            );

            // The attestations of another server, e.g. of another holder of the keys of the roaming network operator:
            // each taken where its signature is one of a trusted key, of a commit held here, and pushed to the subscribers.
            WebSocketServer.AddCommand("addAttestations", request => {

                if (VerifyAttestation is null)
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.SecurityError, "Adding attestations is not enabled here!"));

                if (request.Payload[PropertyKeys.Attestations] is not JArray attestationsJSON || attestationsJSON.Count == 0)
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "The request must contain { attestations: [ … ] }!"));

                var added    = 0;
                var refused  = new JArray();

                foreach (var attestationJSON in attestationsJSON)
                {

                    if (attestationJSON is not JObject json || !RoamingNetworkAttestation.TryParse(json, out var attestation, out var attestationError))
                    {
                        refused.Add("Invalid attestation!");
                        continue;
                    }

                    if (History.TryAddAttestation(attestation, VerifyAttestation, out attestationError, TimeProvider.GetUtcNow()))
                        added++;
                    else
                        refused.Add(attestationError);

                }

                return Task.FromResult(
                           added == 0
                               ? request.Error(POIWebSocketErrorCodes.SecurityError, String.Join(" ", refused.Values<String>()))
                               : request.Respond(new JObject(
                                                     new JProperty("added",    added),
                                                     new JProperty("refused",  refused)
                                                 ))
                       );

            });

            WebSocketServer.AddCommand("keyStatements", request =>

                Task.FromResult(
                    request.Respond(new JObject(
                                        new JProperty(PropertyKeys.KeyStatements, new JArray(History.KeyStatements().Select(statement => statement.ToJSON(Embedded: true))))
                                    ))
                )

            );

            WebSocketServer.AddCommand("chargingStationProof", request => {

                ETagHashAlgorithm? hashAlgorithm = null;

                if (request.Payload[PropertyKeys.HashAlgorithm] is JToken hashAlgorithmJSON)
                {

                    if (hashAlgorithmJSON.Type != JTokenType.String || !ETagHashAlgorithmExtensions.TryParse(hashAlgorithmJSON.Value<String>(), out var parsed))
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Unknown hash algorithm: sha256, sha384 or sha512!"));

                    hashAlgorithm = parsed;

                }

                List<ConformityAssessmentBody_Id>? requestedBodies = null;

                if (request.Payload["conformityAssessmentBodyIds"] is JToken bodyIdsToken)
                {

                    if (bodyIdsToken is not JArray bodyIdsArray)
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "conformityAssessmentBodyIds must be a JSON array of identifications!"));

                    requestedBodies = [];

                    foreach (var bodyIdToken in bodyIdsArray)
                    {
                        if (bodyIdToken.Type != JTokenType.String || !ConformityAssessmentBody_Id.TryParse(bodyIdToken.Value<String>() ?? "", out var bodyId))
                            return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid conformity assessment body identification!"));

                        requestedBodies.Add(bodyId);
                    }

                }

                List<CalibrationLaboratory_Id>? requestedLaboratories = null;

                if (request.Payload["calibrationLaboratoryIds"] is JToken laboratoryIdsToken)
                {

                    if (laboratoryIdsToken is not JArray laboratoryIdsArray)
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "calibrationLaboratoryIds must be a JSON array of identifications!"));

                    requestedLaboratories = [];

                    foreach (var laboratoryIdToken in laboratoryIdsArray)
                    {
                        if (laboratoryIdToken.Type != JTokenType.String || !CalibrationLaboratory_Id.TryParse(laboratoryIdToken.Value<String>() ?? "", out var laboratoryId))
                            return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid calibration laboratory identification!"));

                        requestedLaboratories.Add(laboratoryId);
                    }

                }

                if (request.Payload[PropertyKeys.ChargingStationId] is JToken chargingStationIdJSON)
                    return Task.FromResult(
                               chargingStationIdJSON.Type != JTokenType.String || !ChargingStation_Id.TryParse(chargingStationIdJSON.Value<String>() ?? "", out var chargingStationId)
                                   ? request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid charging station identification!")
                                   : History.TryGetChargingStationProof(chargingStationId, out var proof, out var proofError, hashAlgorithm, TimeProvider.GetUtcNow(), requestedBodies, requestedLaboratories)
                                         ? request.Respond(proof.ToJSON())
                                         : request.Error(POIWebSocketErrorCodes.NotFound, proofError)
                           );

                if (request.Payload[PropertyKeys.EVSEId] is JToken evseIdJSON)
                    return Task.FromResult(
                               evseIdJSON.Type != JTokenType.String || !EVSE_Id.TryParse(evseIdJSON.Value<String>() ?? "", out var evseId)
                                   ? request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid EVSE identification!")
                                   : History.TryGetChargingStationProof(evseId, out var proof, out var proofError, hashAlgorithm, TimeProvider.GetUtcNow(), requestedBodies, requestedLaboratories)
                                         ? request.Respond(proof.ToJSON())
                                         : request.Error(POIWebSocketErrorCodes.NotFound, proofError)
                           );

                return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "The request must name a chargingStationId or an EVSEId!"));

            });

            WebSocketServer.AddCommand("offerProof", request => {

                ETagHashAlgorithm? hashAlgorithm = null;

                if (request.Payload[PropertyKeys.HashAlgorithm] is JToken hashAlgorithmJSON)
                {

                    if (hashAlgorithmJSON.Type != JTokenType.String || !ETagHashAlgorithmExtensions.TryParse(hashAlgorithmJSON.Value<String>(), out var parsed))
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Unknown hash algorithm: sha256, sha384 or sha512!"));

                    hashAlgorithm = parsed;

                }

                EMobilityProvider_Id? providerId = null;

                if (request.Payload[PropertyKeys.EMobilityProviderId] is JToken providerIdJSON)
                {

                    if (providerIdJSON.Type != JTokenType.String || !EMobilityProvider_Id.TryParse(providerIdJSON.Value<String>() ?? "", out var parsedProviderId))
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid e-mobility provider identification!"));

                    providerId = parsedProviderId;

                }

                if (request.Payload[PropertyKeys.EVSEId] is not JToken evseIdJSON)
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "The request must name an EVSEId!"));

                if (evseIdJSON.Type != JTokenType.String || !EVSE_Id.TryParse(evseIdJSON.Value<String>() ?? "", out var evseId))
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid EVSE identification!"));

                return Task.FromResult(
                           History.TryGetOfferProof(evseId, out var proof, out var proofError, providerId, hashAlgorithm, TimeProvider.GetUtcNow())
                               ? request.Respond(proof.ToJSON())
                               : request.Error(POIWebSocketErrorCodes.NotFound, proofError)
                       );

            });

            WebSocketServer.AddCommand("absenceProof", request => {

                ETagHashAlgorithm? hashAlgorithm = null;

                if (request.Payload[PropertyKeys.HashAlgorithm] is JToken hashAlgorithmJSON)
                {
                    if (hashAlgorithmJSON.Type != JTokenType.String ||
                        !ETagHashAlgorithmExtensions.TryParse(hashAlgorithmJSON.Value<String>() ?? "", out var parsed))
                    {
                        return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid hashAlgorithm!"));
                    }
                    hashAlgorithm = parsed;
                }

                var childArray = request.Payload["childArray"]?.Value<String>();
                if (String.IsNullOrWhiteSpace(childArray) || request.Payload["targetIds"] is not JArray targetsArr)
                    return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "absenceProof requires 'childArray' and 'targetIds'!"));

                var targetIds = targetsArr.Select(t => t.Value<String>() ?? "").ToArray();
                var pathSteps = new List<AbsencePathStep>();

                if (request.Payload["path"] is JArray pathArr)
                {
                    foreach (var item in pathArr.OfType<JObject>())
                    {
                        var ca = item["childArray"]?.Value<String>();
                        var id = item["id"]?.        Value<String>();
                        if (String.IsNullOrEmpty(ca) || String.IsNullOrEmpty(id))
                            return Task.FromResult(request.Error(POIWebSocketErrorCodes.FormatViolation, "Invalid absenceProof path step!"));
                        pathSteps.Add(new AbsencePathStep(ca, id));
                    }
                }

                return Task.FromResult(
                           History.TryGetAbsenceProof(pathSteps, childArray, targetIds, out var proof, out var proofError, hashAlgorithm, TimeProvider.GetUtcNow())
                               ? request.Respond(proof.ToJSON())
                               : request.Error(POIWebSocketErrorCodes.FormatViolation, proofError)
                       );

            });

            WebSocketServer.AddTopic(new POIWebSocketTopic(AttestationsTopic,
                                                           "attestation",
                                                           "Every attestation of the head: a signed, short-lived statement of its effectiveTree ETag, which proofs of charging stations are checked against."));

        }

        #endregion

        #region (private static) ConnectAttestations(History, WebSocketServer)

        /// <summary>
        /// Push the attestations of the given history to the subscribers; returns how to stop it.
        /// </summary>
        private static Action ConnectAttestations(RoamingNetworkHistory  History,
                                                  POIWebSocketServer     WebSocketServer)
        {

            OnRoamingNetworkAttestationDelegate onAttestation = attestation =>
                WebSocketServer.Push(AttestationsTopic, attestation.ToJSON());

            History.OnAttestation += onAttestation;

            return () => History.OnAttestation -= onAttestation;

        }

        #endregion

    }

}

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

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Signing credentials of an independent witness for pre-session <see cref="PricePublicationReceipt"/>s
    /// (SPECIFICATION.md, section 14.6).
    /// </summary>
    public sealed record RoamingNetworkPublicationWitnessSigner(String                  WitnessId,
                                                                AsymmetricKeyParameter  PrivateKey,
                                                                String                  KeyId,
                                                                COSEAlgorithm           Algorithm);


    /// <summary>
    /// Result of issuing an independent pre-session <see cref="PricePublicationReceipt"/>.
    /// </summary>
    public sealed record IssuedPricePublicationReceipt(PricePublicationReceipt       Receipt,
                                                       RoamingNetworkPriceStatement  PriceStatement,
                                                       JObject                       PriceStatementJSON,
                                                       JObject                       ChargingTariff,
                                                       RoamingNetworkCheckpoint      Checkpoint)
    {

        public JObject ToJSON()

            => new (new JProperty("receipt",               Receipt.JSON),
                    new JProperty("checkpointId",          Checkpoint.Id.ToString()),
                    new JProperty("priceStatementDigest",  PriceStatement.Digest),
                    new JProperty("priceStatement",        PriceStatementJSON),
                    new JProperty("chargingTariff",        ChargingTariff));

    }


    /// <summary>
    /// Dedicated independent witness service for one or more roaming networks:
    /// (1) follows histories commit-by-commit and witnesses verified checkpoints via <see cref="RoamingNetworkWitnessJournal"/>
    ///     (SPECIFICATION.md, section 10.2), pushing witness signatures back over <see cref="RoamingNetworkPeer"/>; and
    /// (2) independently retrieves publicly served station proofs and CPO-signed price statements to issue pre-session
    ///     <see cref="PricePublicationReceipt"/>s (SPECIFICATION.md, section 14.6).
    /// </summary>
    public sealed class RoamingNetworkWitnessService : IAsyncDisposable
    {

        #region Data

        private sealed class WatchedNetwork(RoamingNetworkTrustAnchor   TrustAnchor,
                                            RoamingNetworkHistory       History,
                                            RoamingNetworkPeer?         Peer,
                                            Action                      Unsubscribe,
                                            Uri?                        PublicBaseURI)
        {
            public RoamingNetworkTrustAnchor  TrustAnchor    { get; set; } = TrustAnchor;
            public RoamingNetworkHistory      History        { get; }      = History;
            public RoamingNetworkPeer?        Peer           { get; }      = Peer;
            public Action                     Unsubscribe    { get; }      = Unsubscribe;
            public Uri?                       PublicBaseURI  { get; }      = PublicBaseURI;
        }

        private readonly ConcurrentDictionary<RoamingNetwork_Id, WatchedNetwork>  networks     = [];
        private readonly HttpClient                                               httpClient;
        private readonly Boolean                                                  ownsHttpClient;
        private readonly Func<Uri, Uri>?                                          publicURLResolver;
        private readonly TimeProvider                                             timeProvider;

        #endregion

        #region Properties

        /// <summary>
        /// The checkpoint witness (key + durable journal), when checkpoint witnessing (section 10.2) is enabled.
        /// </summary>
        public RoamingNetworkWitness?                   CheckpointWitness     { get; }

        /// <summary>
        /// The publication witness signer, when pre-session <see cref="PricePublicationReceipt"/> signing (section 14.6) is enabled.
        /// </summary>
        public RoamingNetworkPublicationWitnessSigner?  PublicationSigner     { get; }

        /// <summary>
        /// The durable journal of all checkpoints signed by this witness, if any.
        /// </summary>
        public RoamingNetworkWitnessJournal?            Journal
            => CheckpointWitness?.Journal;

        /// <summary>
        /// Raised when background checkpoint witnessing encounters an error (e.g. a split-view checkpoint refused by the journal!).
        /// </summary>
        public event Action<RoamingNetworkWitnessService, RoamingNetwork_Id, String>?  OnWitnessRefusal;

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a witness service for checkpoint witnessing, pre-session price-publication receipts, or both.
        /// </summary>
        /// <param name="CheckpointWitness">Checkpoint witness credentials and durable journal (section 10.2).</param>
        /// <param name="PublicationSigner">Price-publication receipt signer (section 14.6).</param>
        /// <param name="HttpClient">Optional HTTP client used when retrieving public price statements and station proofs; without
        /// it, one asking whether the certificate of a server is revoked (<see cref="ServerCertificateRevocation"/>).</param>
        /// <param name="PublicURLResolver">Optional transport resolver mapping a public HTTPS source URL to a local test endpoint in unit tests.</param>
        /// <param name="TimeProvider">Optional time provider.</param>
        public RoamingNetworkWitnessService(RoamingNetworkWitness?                   CheckpointWitness   = null,
                                            RoamingNetworkPublicationWitnessSigner?  PublicationSigner   = null,
                                            HttpClient?                              HttpClient          = null,
                                            Func<Uri, Uri>?                          PublicURLResolver   = null,
                                            TimeProvider?                            TimeProvider        = null)
        {

            if (CheckpointWitness is null && PublicationSigner is null)
                throw new ArgumentException("A witness service requires a CheckpointWitness, a PublicationSigner, or both!");

            this.CheckpointWitness  = CheckpointWitness;
            this.PublicationSigner  = PublicationSigner;
            this.ownsHttpClient     = HttpClient is null;
            this.httpClient         = HttpClient ?? new HttpClient(ServerCertificateRevocation.NewHandler()) { Timeout = TimeSpan.FromSeconds(15) };
            this.publicURLResolver  = PublicURLResolver;
            this.timeProvider       = TimeProvider ?? System.TimeProvider.System;

        }

        #endregion


        #region RegisterHistory(...) / FollowNetworkAsync(...)

        /// <summary>
        /// Attach an already genesis-verified <see cref="RoamingNetworkHistory"/> to this witness service so checkpoints
        /// taken on it are witnessed automatically and its latest verified checkpoint backs price-publication receipts.
        /// </summary>
        public void RegisterHistory(RoamingNetworkTrustAnchor  TrustAnchor,
                                    RoamingNetworkHistory      History,
                                    Uri?                       PublicBaseURI   = null)
        {

            ArgumentNullException.ThrowIfNull(TrustAnchor);
            ArgumentNullException.ThrowIfNull(History);

            if (TrustAnchor.Id != History.RoamingNetworkId)
                throw new ArgumentException($"The trust anchor is for '{TrustAnchor.Id}', not '{History.RoamingNetworkId}'!", nameof(TrustAnchor));

            AttachWatchedNetwork(TrustAnchor, History, Peer: null, PublicBaseURI);

        }

        /// <summary>
        /// Connect to a roaming network's history WebSocket as a dedicated read-only witness peer that verifies commits
        /// one-by-one from <paramref name="GenesisHistory"/> (never joining blindly from an unchecked snapshot, per
        /// SPECIFICATION.md section 10.2), automatically witnesses valid checkpoints, and pushes witness signatures back.
        /// </summary>
        public async Task<RoamingNetworkPeer> FollowNetworkAsync(RoamingNetworkTrustAnchor           TrustAnchor,
                                                                 RoamingNetworkHistory               GenesisHistory,
                                                                 Uri                                 HistoryWebSocketURI,
                                                                 VerifyCheckpointSignatureDelegate?  VerifyCheckpointSignature   = null,
                                                                 Uri?                                PublicBaseURI               = null,
                                                                 CancellationToken                   CancellationToken           = default)
        {

            ArgumentNullException.ThrowIfNull(TrustAnchor);
            ArgumentNullException.ThrowIfNull(GenesisHistory);
            ArgumentNullException.ThrowIfNull(HistoryWebSocketURI);

            var verifier = VerifyCheckpointSignature ?? GenesisHistory.VerifyCertifiedOperatorCheckpointSignature;

            var peer = new RoamingNetworkPeer(
                           HistoryWebSocketURI,
                           GenesisHistory,
                           new RoamingNetworkPeerOptions {
                               TrustAnchor                = TrustAnchor,
                               JoinFromCheckpoint         = false,
                               FollowCheckpoints          = true,
                               PushCheckpoints            = true,
                               FollowPriceStatements      = true,
                               FollowStatusStatements     = true,
                               PushCommits                = false,
                               PushStatus                 = false,
                               PushPriceStatements        = false,
                               PushStatusStatements       = false,
                               PushPendingChangeSets      = false,
                               PushPendingKeyStatements   = false,
                               PushAttestations           = false,
                               VerifyCheckpointSignature  = (cp, sig) => verifier(cp, sig) ||
                                                                         (CheckpointWitness is not null &&
                                                                          sig.Role  == CheckpointWitness.Signer.Role &&
                                                                          sig.KeyId == CheckpointWitness.Signer.KeyId &&
                                                                          cp.VerifySignature(sig, CheckpointWitness.Signer.PublicKey.Key, CheckpointWitness.Signer.KeyId, out _)),
                               FollowKeyStatements        = chain => RoamingNetworkKeyStatement.TryVerifyChain(
                                                                         chain,
                                                                         TrustAnchor.Holders,
                                                                         out var verified,
                                                                         out _,
                                                                         out _,
                                                                         TrustAnchor.MinConsensus,
                                                                         timeProvider.GetUtcNow())
                                                                             ? new RoamingNetworkTrustAnchor(
                                                                                   TrustAnchor.Id,
                                                                                   TrustAnchor.URLs,
                                                                                   verified.Holders,
                                                                                   verified.MinConsensus)
                                                                             : TrustAnchor,
                               MinReconnectDelay          = TimeSpan.FromMilliseconds(50),
                               MaxReconnectDelay          = TimeSpan.FromSeconds(5)
                           }
                       );

            AttachWatchedNetwork(TrustAnchor, GenesisHistory, peer, PublicBaseURI);

            await peer.StartAsync(CancellationToken);

            WitnessPendingCheckpoints(GenesisHistory);

            return peer;

        }

        private void AttachWatchedNetwork(RoamingNetworkTrustAnchor  TrustAnchor,
                                          RoamingNetworkHistory      History,
                                          RoamingNetworkPeer?        Peer,
                                          Uri?                       PublicBaseURI)
        {

            OnRoamingNetworkCheckpointDelegate onCheckpoint = checkpoint => {

                if (CheckpointWitness is null)
                    return;

                if (checkpoint.Signatures.Any(sig => sig.KeyId == CheckpointWitness.Signer.KeyId &&
                                                     sig.Role  == CheckpointWitness.Signer.Role))
                {
                    return;
                }

                // Run asynchronously outside History's historyLock.
                _ = Task.Run(() => {
                    if (!History.TryWitness(checkpoint.Id, CheckpointWitness, out _, out _, out var errorResponse, timeProvider.GetUtcNow()))
                        RaiseRefusal(History.RoamingNetworkId, errorResponse);
                });

            };

            History.OnCheckpoint += onCheckpoint;

            var watched = new WatchedNetwork(TrustAnchor,
                                             History,
                                             Peer,
                                             () => History.OnCheckpoint -= onCheckpoint,
                                             PublicBaseURI);

            if (networks.TryRemove(History.RoamingNetworkId, out var previous))
                previous.Unsubscribe();

            networks[History.RoamingNetworkId] = watched;

            WitnessPendingCheckpoints(History);

        }

        /// <summary>
        /// Witness all checkpoints currently in <paramref name="History"/> that have not yet been signed by this witness.
        /// </summary>
        public Int32 WitnessPendingCheckpoints(RoamingNetworkHistory  History,
                                               DateTimeOffset?        SignedAt   = null)
        {

            if (CheckpointWitness is null)
                return 0;

            var signedCount = 0;

            foreach (var checkpoint in History.Checkpoints)
            {

                if (checkpoint.Signatures.Any(sig => sig.KeyId == CheckpointWitness.Signer.KeyId &&
                                                     sig.Role  == CheckpointWitness.Signer.Role))
                {
                    continue;
                }

                if (History.TryWitness(checkpoint.Id, CheckpointWitness, out _, out _, out var errorResponse, SignedAt ?? timeProvider.GetUtcNow()))
                    signedCount++;
                else
                    RaiseRefusal(History.RoamingNetworkId, errorResponse);

            }

            return signedCount;

        }

        #endregion


        #region IssuePricePublicationReceiptAsync(...)

        /// <summary>
        /// Independently retrieve the CPO-signed price statement from <paramref name="PublicSourceURL"/> and the RNO-attested
        /// charging station proof for <paramref name="EVSEId"/>, verify both against the witness's pinned trust anchor and
        /// latest verified checkpoint, and return a signed <see cref="PricePublicationReceipt"/> (SPECIFICATION.md, section 14.6).
        /// </summary>
        public async Task<(IssuedPricePublicationReceipt? Result, String? ErrorResponse)> IssuePricePublicationReceiptAsync(RoamingNetwork_Id   RoamingNetworkId,
                                                                                                                            EVSE_Id             EVSEId,
                                                                                                                            String              PublicSourceURL,
                                                                                                                            ChargingTariff_Id?  ChargingTariffId    = null,
                                                                                                                            DateTimeOffset?     Now                 = null,
                                                                                                                            CancellationToken   CancellationToken   = default)
        {

            if (PublicationSigner is null)
                return (null, "Price publication receipt signing is not configured on this witness service!");

            if (!networks.TryGetValue(RoamingNetworkId, out var watched))
                return (null, $"The roaming network '{RoamingNetworkId}' is not followed by this witness!");

            if (!WitnessPublicationPolicy.TryGetPublicURL(PublicSourceURL, out var normalizedPublicSourceURL, out var urlError))
                return (null, $"'{PublicSourceURL}' is not a valid public HTTPS source URL (SPECIFICATION.md, section 14.6): {urlError}");

            var observedAt = DateTimeOffset.FromUnixTimeMilliseconds((Now ?? timeProvider.GetUtcNow()).ToUnixTimeMilliseconds());

            if (watched.History.LatestCheckpoint is not RoamingNetworkCheckpoint latestCheckpoint)
                return (null, $"This witness holds no verified checkpoint of the roaming network '{RoamingNetworkId}' yet!");

            if (latestCheckpoint.CreatedAt > observedAt)
                return (null, $"The latest checkpoint '{latestCheckpoint.Id}' was created after the observation time!");

            var sourceURI  = new Uri(normalizedPublicSourceURL, UriKind.Absolute);
            var proofURI   = DeriveProofURI(watched, EVSEId, sourceURI);

            String priceBody;
            String proofBody;

            try
            {
                var fetchPriceURI  = publicURLResolver is not null ? publicURLResolver(sourceURI) : sourceURI;
                var fetchProofURI  = publicURLResolver is not null ? publicURLResolver(proofURI)  : proofURI;

                priceBody          = await httpClient.GetStringAsync(fetchPriceURI, CancellationToken);
                proofBody          = await httpClient.GetStringAsync(fetchProofURI, CancellationToken);
            }
            catch (Exception e)
            {
                return (null, "Failed to retrieve public price statement or station proof: " + e.Message);
            }

            if (!RoamingNetworkProof.TryParse(proofBody, out var stationProof, out var proofParseError))
                return (null, "Invalid station proof served publicly: " + proofParseError);

            // Follow key statements if the RNO rotated keys or changed holders since the pinned trust anchor.
            var trustAnchor = watched.TrustAnchor;
            var chain       = watched.History.KeyStatements();

            if (chain.Count > 0 &&
                RoamingNetworkKeyStatement.TryVerifyChain(chain,
                                                          trustAnchor.Holders,
                                                          out var verifiedStatement,
                                                          out _,
                                                          out _,
                                                          trustAnchor.MinConsensus,
                                                          observedAt))
            {
                trustAnchor = new RoamingNetworkTrustAnchor(trustAnchor.Id,
                                                            trustAnchor.URLs,
                                                            verifiedStatement.Holders,
                                                            verifiedStatement.MinConsensus);
            }

            if (!VerifiedChargingStation.TryVerify(trustAnchor,
                                                   stationProof,
                                                   out var verifiedStation,
                                                   out var verifyError,
                                                   EVSEId: EVSEId.ToString(),
                                                   At:     observedAt))
            {
                return (null, "The publicly served station proof could not be verified against the trust anchor: " + verifyError);
            }

            if (!TrySelectProvenTariffAndStatement(priceBody,
                                                   verifiedStation,
                                                   EVSEId,
                                                   ChargingTariffId,
                                                   observedAt,
                                                   out var statementJSON,
                                                   out var parsedStatement,
                                                   out var selectedTariffJSON,
                                                   out var selectError))
            {
                return (null, selectError);
            }

            var signedAt = DateTimeOffset.FromUnixTimeMilliseconds((Now ?? timeProvider.GetUtcNow()).ToUnixTimeMilliseconds());
            if (signedAt < observedAt)
                signedAt = observedAt;

            try
            {

                var receipt = PricePublicationReceipt.Create(PublicationSigner.PrivateKey,
                                                             PublicationSigner.KeyId,
                                                             PublicationSigner.Algorithm,
                                                             RoamingNetworkId,
                                                             EVSEId.ToString(),
                                                             statementJSON,
                                                             selectedTariffJSON,
                                                             latestCheckpoint.Id,
                                                             PublicationSigner.WitnessId,
                                                             normalizedPublicSourceURL,
                                                             observedAt,
                                                             signedAt);

                return (new IssuedPricePublicationReceipt(receipt, parsedStatement, statementJSON, selectedTariffJSON, latestCheckpoint), null);

            }
            catch (Exception e)
            {
                return (null, "Failed to create price publication receipt: " + e.Message);
            }

        }

        #endregion


        #region (private static) Helpers

        private static Uri DeriveProofURI(WatchedNetwork  Watched,
                                          EVSE_Id         EVSEId,
                                          Uri             SourceURI)
        {

            if (Watched.PublicBaseURI is Uri configuredBase)
                return new Uri($"{configuredBase.ToString().TrimEnd('/')}/RNs/{Watched.TrustAnchor.Id}/EVSEs/{Uri.EscapeDataString(EVSEId.ToString())}/proof");

            var text = SourceURI.GetLeftPart(UriPartial.Path);
            var idx  = text.IndexOf($"/RNs/{Watched.TrustAnchor.Id}/", StringComparison.OrdinalIgnoreCase);

            if (idx >= 0)
            {
                var prefix = text[..(idx + $"/RNs/{Watched.TrustAnchor.Id}".Length)];
                return new Uri($"{prefix}/EVSEs/{Uri.EscapeDataString(EVSEId.ToString())}/proof");
            }

            var fallbackBase = Watched.TrustAnchor.URLs[0].ToString().TrimEnd('/');
            return new Uri($"{fallbackBase}/EVSEs/{Uri.EscapeDataString(EVSEId.ToString())}/proof");

        }

        private static Boolean TrySelectProvenTariffAndStatement(String                                                PriceBody,
                                                                 VerifiedChargingStation                               Station,
                                                                 EVSE_Id                                               EVSEId,
                                                                 ChargingTariff_Id?                                    RequestedTariffId,
                                                                 DateTimeOffset                                        ObservedAt,
                                                                 [NotNullWhen(true)]  out JObject?                     StatementJSON,
                                                                 [NotNullWhen(true)]  out RoamingNetworkPriceStatement? ParsedStatement,
                                                                 [NotNullWhen(true)]  out JObject?                     SelectedTariffJSON,
                                                                 [NotNullWhen(false)] out String?                      ErrorResponse)
        {

            StatementJSON       = null;
            ParsedStatement     = null;
            SelectedTariffJSON  = null;

            JToken? parsedToken;

            try
            {
                parsedToken = POIJSON.Read(PriceBody);
            }
            catch (Exception e)
            {
                ErrorResponse = "Invalid JSON served at publicSourceURL: " + e.Message;
                return false;
            }

            var candidateObjects = parsedToken switch {
                                       JObject obj when obj[POI_API.PropertyKeys.PriceStatements] is JArray arr => arr.OfType<JObject>().ToArray(),
                                       JObject single                                                           => [ single ],
                                       JArray array                                                             => array.OfType<JObject>().ToArray(),
                                       _                                                                        => []
                                   };

            if (candidateObjects.Length == 0)
            {
                ErrorResponse = "No price statement was returned at publicSourceURL!";
                return false;
            }

            if (!Station.Tariffs.TryGetValue(EVSEId.ToString(), out var evseTariffs) || evseTariffs.IsDefaultOrEmpty)
            {
                var matchingKey = Station.Tariffs.Keys.FirstOrDefault(k => EVSE_Id.TryParse(k, out var parsedId) && parsedId == EVSEId);
                if (matchingKey is null || !Station.Tariffs.TryGetValue(matchingKey, out evseTariffs) || evseTariffs.IsDefaultOrEmpty)
                {
                    ErrorResponse = $"The proven EVSE '{EVSEId}' names no charging tariffs!";
                    return false;
                }
            }

            var stationId   = VerifiedChargingStation.IdOf(Station.ChargingStation);
            var poolId      = VerifiedChargingStation.IdOf(Station.ChargingPool);
            var operatorId  = VerifiedChargingStation.IdOf(Station.Operator);

            // Specificity: EVSE (3) > ChargingStation (2) > ChargingPool (1) (SPECIFICATION.md, section 12.1).
            var verifiedStatements = new List<(Int32 Specificity, JObject Raw, RoamingNetworkPriceStatement Statement)>();

            foreach (var raw in candidateObjects)
            {

                if (!RoamingNetworkPriceStatement.TryParse(raw, out var statement, out _))
                    continue;

                if (statement.RoamingNetworkId != Station.RoamingNetworkId ||
                    statement.Signer.ToString() != operatorId              ||
                    !statement.IsValidAt(ObservedAt)                       ||
                    statement.SignedAt > ObservedAt)
                {
                    continue;
                }

                var specificity = statement.EntityType switch {
                                      nameof(EVSE)             when EVSE_Id.           TryParse(statement.EntityId, out var eid) && eid == EVSEId => 3,
                                      nameof(ChargingStation)  when String.Equals(statement.EntityId, stationId, StringComparison.OrdinalIgnoreCase) => 2,
                                      nameof(ChargingPool)     when String.Equals(statement.EntityId, poolId,    StringComparison.OrdinalIgnoreCase) => 1,
                                      _ => 0
                                  };

                if (specificity == 0)
                    continue;

                var signingKey = Station.OperatorSigningKeys.FirstOrDefault(key => key.Id == statement.KeyId);

                if (signingKey is null                              ||
                    !signingKey.MaySign(POIKeyUsages.PriceStatements) ||
                    !signingKey.IsValidAt(statement.SignedAt)       ||
                    !signingKey.IsValidAt(ObservedAt)               ||
                    !statement.TryVerify([ signingKey ], out _))
                {
                    continue;
                }

                verifiedStatements.Add((specificity, raw, statement));

            }

            if (verifiedStatements.Count == 0)
            {
                ErrorResponse = $"No valid CPO-signed price statement covering '{EVSEId}' at {ObservedAt.ToISO8601()} was found at publicSourceURL!";
                return false;
            }

            foreach (var (_, raw, statement) in verifiedStatements.OrderByDescending(item => item.Specificity).ThenByDescending(item => item.Statement.Sequence))
            {

                var prices = (raw["priceStatus"]?["prices"] as JArray)?.OfType<JObject>().ToArray() ?? [];

                foreach (var priceEntry in prices)
                {

                    var priceTariffIdText = priceEntry["chargingTariffId"]?.Value<String>();

                    if (String.IsNullOrWhiteSpace(priceTariffIdText) ||
                        !ChargingTariff_Id.TryParse(priceTariffIdText, out var priceTariffId))
                    {
                        continue;
                    }

                    if (RequestedTariffId.HasValue && priceTariffId != RequestedTariffId.Value)
                        continue;

                    var matchingTariff = evseTariffs.FirstOrDefault(t => ChargingTariff_Id.TryParse(VerifiedChargingStation.IdOf(t), out var tid) && tid == priceTariffId);

                    if (matchingTariff is not null)
                    {
                        StatementJSON       = raw;
                        ParsedStatement     = statement;
                        SelectedTariffJSON  = matchingTariff;
                        ErrorResponse       = null;
                        return true;
                    }

                }

            }

            ErrorResponse = RequestedTariffId.HasValue
                                ? $"No verified price statement at publicSourceURL names the tariff '{RequestedTariffId.Value}' of EVSE '{EVSEId}'!"
                                : $"No verified price statement at publicSourceURL matches a proven charging tariff of EVSE '{EVSEId}'!";
            return false;

        }

        private void RaiseRefusal(RoamingNetwork_Id  RoamingNetworkId,
                                  String             Reason)
        {
            try
            {
                OnWitnessRefusal?.Invoke(this, RoamingNetworkId, Reason);
            }
            catch
            { }
        }

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            foreach (var watched in networks.Values)
            {
                watched.Unsubscribe();
                if (watched.Peer is not null)
                    await watched.Peer.DisposeAsync();
            }

            networks.Clear();

            if (ownsHttpClient)
                httpClient.Dispose();

        }

        #endregion

    }

}

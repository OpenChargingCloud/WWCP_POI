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

using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// An EVSE as a POI server proved it: its charging station, verified against a trust anchor, and the current price
    /// statements of the EVSE, its station and its pool, as the server holds them. Their signatures are checked where they
    /// are used (VerifiedChargingStation.TryGetCurrentPrices), against the signing keys of the operator the proof gives.
    /// </summary>
    /// <param name="EVSEId">The EVSE.</param>
    /// <param name="Station">Its charging station, verified.</param>
    /// <param name="PriceStatements">The current price statements of the EVSE, its station and its pool.</param>
    /// <param name="TrustAnchor">The trust anchor the station was verified against: the one given, or the one its key
    /// statements lead to from it.</param>
    /// <param name="URL">The URL of the roaming network that answered.</param>
    /// <param name="At">When it was verified.</param>
    public sealed record ProvenEVSE(EVSE_Id                                      EVSEId,
                                    VerifiedChargingStation                      Station,
                                    IReadOnlyList<RoamingNetworkPriceStatement>  PriceStatements,
                                    RoamingNetworkTrustAnchor                    TrustAnchor,
                                    URL                                          URL,
                                    DateTimeOffset                               At);


    /// <summary>
    /// An answer of a POI server that is validly signed and yet older than what was seen before (LastSeenVersions), or
    /// something else in its place. Its server may be just behind, or keep something back: worth telling whoever runs it.
    /// </summary>
    /// <param name="URL">The URL of the roaming network that answered.</param>
    /// <param name="Description">What is older, or contradicts what was seen.</param>
    public sealed record OutdatedAnswer(URL     URL,
                                        String  Description);


    /// <summary>
    /// What a ChargingStationProofClient found of an EVSE: the EVSE proven, or why not.
    /// </summary>
    public sealed class ChargingStationProofResult
    {

        /// <summary>
        /// The EVSE proven; null where it is not.
        /// </summary>
        public ProvenEVSE?  EVSE             { get; }

        /// <summary>
        /// Why it is not proven; null where it is.
        /// </summary>
        public String?      ErrorResponse    { get; }

        /// <summary>
        /// The answers passed over as they are older than what was seen before, also where a later URL proved the EVSE.
        /// </summary>
        public IReadOnlyList<OutdatedAnswer>  OutdatedAnswers    { get; }

        /// <summary>
        /// Whether it is proven.
        /// </summary>
        public Boolean      IsProven
            => EVSE is not null;

        private ChargingStationProofResult(ProvenEVSE?                     EVSE,
                                           String?                         ErrorResponse,
                                           IReadOnlyList<OutdatedAnswer>?  OutdatedAnswers)
        {
            this.EVSE             = EVSE;
            this.ErrorResponse    = ErrorResponse;
            this.OutdatedAnswers  = OutdatedAnswers ?? [];
        }

        /// <summary>
        /// The EVSE proven.
        /// </summary>
        public static ChargingStationProofResult Proven(ProvenEVSE                      EVSE,
                                                        IReadOnlyList<OutdatedAnswer>?  OutdatedAnswers   = null)
            => new (EVSE, null, OutdatedAnswers);

        /// <summary>
        /// Why the EVSE is not proven.
        /// </summary>
        public static ChargingStationProofResult NotProven(String                          ErrorResponse,
                                                           IReadOnlyList<OutdatedAnswer>?  OutdatedAnswers   = null)
            => new (null, ErrorResponse, OutdatedAnswers);

        public override String ToString()
            => EVSE is not null
                   ? $"{EVSE.EVSEId} proven at {EVSE.URL}"
                   : ErrorResponse ?? "";

    }


    /// <summary>
    /// A client asking a POI server for an EVSE as an app does that has no history of the roaming network: the proof of its
    /// charging station (GET ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/proof), the key statements of the roaming network operator
    /// (GET ~/RNs/{RN_Id}/keyStatements) and the current price statements of the EVSE, its station and its pool
    /// (GET ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/priceStatements), at the URLs of a trust anchor pinned beforehand, the preferred
    /// one first and the next where one does not answer or proves nothing. The proof is verified against the trust anchor,
    /// or against the one the key statements lead to from it, where the operator changed its identity keys since; no server
    /// needs to be trusted. Given the latest versions the caller saw (LastSeenVersions), a server giving older ones is passed
    /// over as well; several servers need not agree. E.g. a web payment page of a charging station management system
    /// starting an EV Taler session with its backend (EVTalerSessionContext) without a POI server of its own.
    /// </summary>
    public sealed class ChargingStationProofClient : IDisposable
    {

        #region Data

        /// <summary>
        /// How long a request waits for its answer by default.
        /// </summary>
        public static readonly TimeSpan  DefaultRequestTimeout   = TimeSpan.FromSeconds(15);

        /// <summary>
        /// How long all URLs are asked for an EVSE by default.
        /// </summary>
        public static readonly TimeSpan  DefaultTotalTimeout     = TimeSpan.FromSeconds(30);

        /// <summary>
        /// The most bytes an answer is read of by default.
        /// </summary>
        public const           Int32     DefaultMaxResponseSize  = 16 * 1024 * 1024;

        private readonly HttpClient  httpClient;

        #endregion

        #region Properties

        /// <summary>
        /// How long a request waits for its answer.
        /// </summary>
        public TimeSpan      RequestTimeout     { get; }

        /// <summary>
        /// How long all URLs are asked for an EVSE, all requests together: each for an equal share of the time left.
        /// </summary>
        public TimeSpan      TotalTimeout       { get; }

        /// <summary>
        /// The most bytes an answer is read of: a larger one is refused.
        /// </summary>
        public Int32         MaxResponseSize    { get; }

        /// <summary>
        /// The time a proof is verified at, unless one is given.
        /// </summary>
        public TimeProvider  TimeProvider       { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a client asking POI servers for EVSEs.
        /// </summary>
        /// <param name="Handler">An optional HTTP message handler, e.g. one of a test; the client then leaves it open. Without
        /// it, one asking whether the certificate of a server is revoked (<see cref="ServerCertificateRevocation"/>).</param>
        /// <param name="RequestTimeout">How long a request waits for its answer.</param>
        /// <param name="MaxResponseSize">The most bytes an answer is read of.</param>
        /// <param name="TimeProvider">The time a proof is verified at, unless one is given.</param>
        /// <param name="TotalTimeout">How long all URLs are asked for an EVSE, all requests together.</param>
        public ChargingStationProofClient(HttpMessageHandler?  Handler           = null,
                                          TimeSpan?            RequestTimeout    = null,
                                          Int32?               MaxResponseSize   = null,
                                          TimeProvider?        TimeProvider      = null,
                                          TimeSpan?            TotalTimeout      = null)
        {

            if (RequestTimeout.HasValue && RequestTimeout.Value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(RequestTimeout), "A request waits some time for its answer!");

            if (TotalTimeout.HasValue && TotalTimeout.Value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(TotalTimeout), "The URLs are asked for some time!");

            if (MaxResponseSize.HasValue && MaxResponseSize.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxResponseSize), "An answer is read of at least one byte!");

            this.RequestTimeout   = RequestTimeout  ?? DefaultRequestTimeout;
            this.TotalTimeout     = TotalTimeout    ?? DefaultTotalTimeout;
            this.MaxResponseSize  = MaxResponseSize ?? DefaultMaxResponseSize;
            this.TimeProvider     = TimeProvider    ?? TimeProvider.System;
            this.httpClient       = new HttpClient(Handler ?? ServerCertificateRevocation.NewHandler(), disposeHandler: Handler is null) {
                                        Timeout = Timeout.InfiniteTimeSpan
                                    };

        }

        #endregion


        #region GetEVSE(TrustAnchor, EVSEId, At = null, CancellationToken = default, LastSeen = null)

        /// <summary>
        /// The given EVSE as the URLs of the given trust anchor prove it, the preferred one first: its charging station,
        /// verified at the given time, and its current price statements; or why none proves it within the TotalTimeout. With
        /// the latest versions seen given, a URL giving older ones proves nothing (OutdatedAnswers), and what is given is
        /// remembered in them.
        /// </summary>
        /// <param name="TrustAnchor">The trust anchor of the roaming network, pinned beforehand.</param>
        /// <param name="EVSEId">The EVSE.</param>
        /// <param name="At">The time to verify at; now by default.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        /// <param name="LastSeen">The latest versions the caller saw, if it keeps them.</param>
        public async Task<ChargingStationProofResult> GetEVSE(RoamingNetworkTrustAnchor  TrustAnchor,
                                                              EVSE_Id                    EVSEId,
                                                              DateTimeOffset?            At                  = null,
                                                              CancellationToken          CancellationToken   = default,
                                                              LastSeenVersions?          LastSeen            = null)
        {

            var at        = At ?? TimeProvider.GetUtcNow();
            var errors    = new List<String>();
            var outdated  = new List<OutdatedAnswer>();
            var asked     = Stopwatch.StartNew();

            for (var i = 0; i < TrustAnchor.URLs.Length; i++)
            {

                CancellationToken.ThrowIfCancellationRequested();

                var url   = TrustAnchor.URLs[i];

                // An equal share of the time left: a server that does not answer leaves the next ones theirs.
                var left  = (TotalTimeout - asked.Elapsed) / (TrustAnchor.URLs.Length - i);

                if (left <= TimeSpan.Zero)
                {
                    errors.Add($"{url}: No time was left to ask it.");
                    continue;
                }

                using var share = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
                share.CancelAfter(left);

                var seenBefore = LastSeen?.Seen;

                try
                {

                    var (evse, error) = await TryAt(url, TrustAnchor, EVSEId, at, share.Token);

                    if (evse is not null && LastSeen is not null)
                    {

                        if (!evse.Station.TryGetCurrentPrices(evse.PriceStatements, out _, out var pricesError, at))
                            (evse, error) = (null, $"The price statements are not verified: {pricesError}");

                        else if (LastSeen.Take(evse, seenBefore!) is String older)
                        {
                            outdated.Add(new OutdatedAnswer(url, older));
                            (evse, error) = (null, older);
                        }

                    }

                    if (evse is not null)
                        return ChargingStationProofResult.Proven(evse, outdated);

                    errors.Add($"{url}: {error}");

                }
                catch (OperationCanceledException) when (!CancellationToken.IsCancellationRequested)
                {
                    errors.Add($"{url}: The server did not answer in its share of the time all URLs are asked for.");
                }

            }

            return ChargingStationProofResult.NotProven($"The EVSE '{EVSEId}' is proven at no URL of the roaming network '{TrustAnchor.Id}': {String.Join(" | ", errors)}",
                                                        outdated);

        }

        #endregion


        #region (private) TryAt(URL, TrustAnchor, EVSEId, At, CancellationToken)

        private async Task<(ProvenEVSE? EVSE, String? Error)> TryAt(URL                        URL,
                                                                    RoamingNetworkTrustAnchor  TrustAnchor,
                                                                    EVSE_Id                    EVSEId,
                                                                    DateTimeOffset             At,
                                                                    CancellationToken          CancellationToken)
        {

            var baseURL  = URL.ToString().TrimEnd('/');
            var evse     = Uri.EscapeDataString(EVSEId.ToString());

            #region The proof of the charging station

            var (proofText, error) = await Get($"{baseURL}/EVSEs/{evse}/proof", CancellationToken);

            if (proofText is null)
                return (null, $"The proof of the charging station is not read: {error}");

            if (!RoamingNetworkProof.TryParse(proofText, out var proof, out error))
                return (null, $"The proof of the charging station is invalid: {error}");

            #endregion

            #region The key statements: where the operator changed its identity keys since the trust anchor

            var (keyStatementsText, keyStatementsError) = await Get($"{baseURL}/keyStatements", CancellationToken);

            if (keyStatementsText is null)
                return (null, $"The key statements are not read: {keyStatementsError}");

            if (!TryReadArray(keyStatementsText, POI_API.PropertyKeys.KeyStatements, out var keyStatementsJSON, out error))
                return (null, $"The key statements are invalid: {error}");

            var keyStatements = new List<RoamingNetworkKeyStatement>();

            foreach (var keyStatementJSON in keyStatementsJSON)
            {

                if (keyStatementJSON is not JObject json || !RoamingNetworkKeyStatement.TryParse(json, out var keyStatement, out error))
                    return (null, $"A key statement is invalid: {error ?? "no JSON object"}");

                keyStatements.Add(keyStatement);

            }

            var trustAnchor  = TrustAnchor;
            String? chainError = null;

            if (keyStatements.Count > 0)
            {
                if (RoamingNetworkKeyStatement.TryVerifyChain(keyStatements,
                                                              TrustAnchor.Holders,
                                                              out var verifiedStatement,
                                                              out _,
                                                              out chainError,
                                                              TrustAnchor.MinConsensus,
                                                              At))
                {
                    trustAnchor = new RoamingNetworkTrustAnchor(TrustAnchor.Id,
                                                                TrustAnchor.URLs,
                                                                verifiedStatement.Holders,
                                                                verifiedStatement.MinConsensus);
                }
            }

            #endregion

            #region The charging station, verified

            if (!VerifiedChargingStation.TryVerify(trustAnchor,
                                                   proof,
                                                   out var station,
                                                   out error,
                                                   EVSEId:  EVSEId.ToString(),
                                                   At:      At))
                return (null, chainError is null
                                  ? $"The proof of the charging station is not verified: {error}"
                                  : $"The proof of the charging station is not verified: {error} (the key statements lead to no trust anchor from the one given: {chainError})");

            #endregion

            #region The current price statements

            var (priceStatementsText, priceStatementsError) = await Get($"{baseURL}/EVSEs/{evse}/priceStatements", CancellationToken);

            if (priceStatementsText is null)
                return (null, $"The price statements are not read: {priceStatementsError}");

            if (!TryReadArray(priceStatementsText, POI_API.PropertyKeys.PriceStatements, out var priceStatementsJSON, out error))
                return (null, $"The price statements are invalid: {error}");

            var priceStatements = new List<RoamingNetworkPriceStatement>();

            foreach (var priceStatementJSON in priceStatementsJSON)
            {

                if (priceStatementJSON is not JObject json || !RoamingNetworkPriceStatement.TryParse(json, out var priceStatement, out error))
                    return (null, $"A price statement is invalid: {error ?? "no JSON object"}");

                priceStatements.Add(priceStatement);

            }

            #endregion

            return (new ProvenEVSE(EVSEId,
                                   station,
                                   priceStatements,
                                   trustAnchor,
                                   URL,
                                   At),
                    null);

        }

        #endregion

        #region (private) Get(URL, CancellationToken)

        /// <summary>
        /// The text of the answer to a GET of the given URL, read up to MaxResponseSize bytes; or why there is none.
        /// </summary>
        private async Task<(String? Text, String? Error)> Get(String             URL,
                                                              CancellationToken  CancellationToken)
        {

            using var timeout  = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            timeout.CancelAfter(RequestTimeout);

            using var request  = new HttpRequestMessage(HttpMethod.Get, URL);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            try
            {

                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                if (response.StatusCode != System.Net.HttpStatusCode.OK)
                    return (null, $"The server answered {(Int32) response.StatusCode}.");

                if (response.Content.Headers.ContentLength > MaxResponseSize)
                    return (null, $"The answer is larger than {MaxResponseSize} bytes.");

                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var       buffer = new MemoryStream();

                var chunk = new Byte[81920];
                Int32 read;

                while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
                {

                    if (buffer.Length + read > MaxResponseSize)
                        return (null, $"The answer is larger than {MaxResponseSize} bytes.");

                    buffer.Write(chunk, 0, read);

                }

                return (Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (Int32) buffer.Length), null);

            }
            catch (OperationCanceledException) when (!CancellationToken.IsCancellationRequested)
            {
                return (null, "The server did not answer in time.");
            }
            catch (HttpRequestException e)
            {
                return (null, $"The server is not reached: {e.Message}");
            }

        }

        #endregion

        #region (private static) TryReadArray(Text, Property, out Array, out ErrorResponse)

        /// <summary>
        /// The array of the given property of the JSON object of the given text.
        /// </summary>
        private static Boolean TryReadArray(String       Text,
                                            String       Property,
                                            out JArray   Array,
                                            out String?  ErrorResponse)
        {

            Array = new JArray();

            JToken json;

            try
            {
                json = POIJSON.Read(Text);
            }
            catch (Exception e)
            {
                ErrorResponse = $"No JSON: {e.Message}";
                return false;
            }

            if (json is not JObject { } jsonObject || jsonObject[Property] is not JArray array)
            {
                ErrorResponse = $"No JSON object with an array '{Property}'!";
                return false;
            }

            Array          = array;
            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region Dispose()

        public void Dispose()
            => httpClient.Dispose();

        #endregion

    }

}

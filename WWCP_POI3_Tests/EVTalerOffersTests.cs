/*
 * Copyright (c) 2014-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// EV Taler, phase 3 (concepts/EVTaler.md, sections 6 and 9): the offers of a POI server for the operator its backend
    /// serves, over HTTP, against a merchant backend and a charging station management system played by the test; and the
    /// offersURL of the operator's evTaler.
    /// </summary>
    [TestFixture]
    public class EVTalerOffersTests
    {

        #region Data

        private static readonly DateTimeOffset              Created         = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

        private static readonly RoamingNetwork_Id           RN              = RoamingNetwork_Id.         Parse("rn1");
        private static readonly ChargingStationOperator_Id  GEF             = ChargingStationOperator_Id.Parse("DE*GEF");
        private static readonly ChargingPool_Id             P1              = ChargingPool_Id.           Parse("DE*GEF*P1");
        private static readonly ChargingStation_Id          S1              = ChargingStation_Id.        Parse("DE*GEF*S1");
        private static readonly EVSE_Id                     E1              = EVSE_Id.                   Parse("DE*GEF*E1*1");
        private static readonly EVSE_Id                     E2              = EVSE_Id.                   Parse("DE*GEF*E1*2");
        private static readonly ChargingTariff_Id           AdHoc           = ChargingTariff_Id.         Parse("DE*GEF*T_ADHOC");

        private const   String  MeterSerial      = "M-1";
        private const   String  Encoding_        = "WWCP-TEST";
        private const   String  AccessToken      = "secret-token:test";

        private const   String  MerchantURL      = "https://taler.gef.example/instances/de-gef/";
        private const   String  MerchantKey      = "ESMBKNR5CMZPAYH9AD0QNKCPYSJSE0EN5MH4FMPKN683R63HMD3G";
        private const   String  OtherKey         = "YJ7H5JVNVM5SG5FAE3BGQ35AEPHXBH27MWNRPFQ0SVW9BH0BN9B0";
        private const   String  EURExchangeKey   = "F80MFRG8HVH6R9CQ47KRFQSJP3T6DBJ4K1D9B703RJY3Z39TBMJ0";
        private const   String  EURExchangeURL   = "https://exchange.example.eu/";

        private static readonly ECDsa  Meter = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        #endregion

        #region OneTimeTearDown()

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            Meter.Dispose();
        }

        #endregion


        #region (static) NewNetwork()

        /// <summary>
        /// DE*GEF accepting EV Taler at two EVSEs: its merchant, an ad hoc tariff of a flat fee of 0.50 € and 0.65 €/kWh,
        /// billed per Wh, and the energy meter of DE*GEF*E1*1 with its measurement key.
        /// </summary>
        private static RoamingNetwork NewNetwork()

            => new RoamingNetwork(RN,
                    Created:                   Created,
                    ChargingStationOperators:  [ new ChargingStationOperator(GEF,
                                                                             Created:          Created,
                                                                             EVTaler:          new EVTalerMerchant(URL.Parse(MerchantURL),
                                                                                                                   MerchantKey,
                                                                                                                   [ new EVTalerExchange(EURExchangeKey, URL.Parse(EURExchangeURL), Currency.EUR, new ImmutableI18NString([ new I18NPair(Languages.en, "Example Exchange") ])) ],
                                                                                                                   URL.Parse("https://poi.gef.example/RNs/rn1/")),
                                                                             ChargingTariffs:  [ new ChargingTariff(AdHoc,
                                                                                                                    Currency.EUR,
                                                                                                                    [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.FLAT,   0.50m),
                                                                                                                                                  new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.65m, StepSize: 1) ]) ],
                                                                                                                    TariffType:  ChargingTariffType.AD_HOC_PAYMENT,
                                                                                                                    Created:     Created) ],
                                                                             ChargingPools:    [ new ChargingPool(P1,
                                                                                                                  PaymentOptions:    [ PaymentOptions.EVTaler ],
                                                                                                                  AuthenticationModes:  [ AuthenticationMode.SecureDynamicQRCode([ SecureDynamicQRCodeChannels.Display ]) ],
                                                                                                                  Created:           Created,
                                                                                                                  ChargingStations:  [ new ChargingStation(S1,
                                                                                                                                                           Created:  Created,
                                                                                                                                                           EVSEs:    [ new EVSE(E1,
                                                                                                                                                                                ChargingTariffIds:  [ AdHoc ],
                                                                                                                                                                                EnergyMeter:        new EnergyMeter(EnergyMeter_Id.Parse("meter-1"),
                                                                                                                                                                                                                    SerialNumber:  SerialNumber.Parse(MeterSerial),
                                                                                                                                                                                                                    PublicKeys:    [ new MeasurementPublicKey(Meter.ExportSubjectPublicKeyInfo()) ],
                                                                                                                                                                                                                    Created:       Created),
                                                                                                                                                                                Created:            Created),
                                                                                                                                                                       new EVSE(E2,
                                                                                                                                                                                ChargingTariffIds:  [ AdHoc ],
                                                                                                                                                                                Created:            Created) ]) ]) ]) ]).WithKeys();

        #endregion

        #region (static) NewHistory(Now)

        /// <summary>
        /// The history of the network, its operator stating its keys and attesting its head now.
        /// </summary>
        private static RoamingNetworkHistory NewHistory(DateTimeOffset Now)
        {

            var history   = RoamingNetworkHistory.Start(NewNetwork());
            var network   = history.Head.RoamingNetwork;
            var signing   = TestParties.Key(TestParties.Party(network), POIKeyKind.Signing);
            var identity  = TestParties.Key(TestParties.Party(network), POIKeyKind.Identity);

            var keyStatement = RoamingNetworkKeyStatement.Create(identity.Private,
                                                                 COSEAlgorithm.ES512,
                                                                 1,
                                                                 network.Id,
                                                                 network.Operator!.Id,
                                                                 [ identity.Public ],
                                                                 Now.AddHours(-2),
                                                                 Now.AddDays(30));

            var certificate  = RoamingNetworkSigningKeyCertificate.Create(identity.Private,
                                                                          COSEAlgorithm.ES512,
                                                                          network.Operator!.Id,
                                                                          signing.Public,
                                                                          Now.AddHours(-2));

            var result       = history.Commit(network.CreateSignedChangeSet([ RoamingNetworkChange.UpdateProperty(network.Operator!, RoamingNetworkKeyStatement.JSONProperty,          null, keyStatement.ToJSON()),
                                                                              RoamingNetworkChange.UpdateProperty(network.Operator!, RoamingNetworkSigningKeyCertificate.JSONProperty, null, new JArray(certificate.ToJSON(Embedded: true))) ],
                                                                            CreatedAt: Now.AddHours(-2)));

            Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

            history.AttestationSigners = [ new RoamingNetworkCommitSigner(signing.Private, signing.Public.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];

            Assert.That(history.TryAttest(out _, out var attestError, Now),  Is.True, attestError);

            return history;

        }

        #endregion


        #region (static) MeterValue(Energy, At)

        /// <summary>
        /// A signed meter value of the test format: the payload, a JSON text naming the meter, the time and the energy
        /// register, and its ECDSA signature, both in a JSON object, Base64 encoded as OCPP 2.1 sends it.
        /// </summary>
        private static EVTalerSignedMeterValue MeterValue(Decimal         Energy,
                                                          DateTimeOffset  At)
        {

            var payload    = new JObject(new JProperty("serial", MeterSerial),
                                         new JProperty("time",   At.ToISO8601()),
                                         new JProperty("kWh",    Energy.ToString(CultureInfo.InvariantCulture))).ToString(Newtonsoft.Json.Formatting.None);

            var signature  = Meter.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256);

            return new EVTalerSignedMeterValue(Convert.ToBase64String(Encoding.UTF8.GetBytes(new JObject(new JProperty("payload",   payload),
                                                                                                          new JProperty("signature", Convert.ToBase64String(signature))).ToString(Newtonsoft.Json.Formatting.None))),
                                               Encoding_,
                                               "ECDSA-secp256r1-SHA256");

        }

        #endregion

        #region (static) VerifyMeterValue(Value, Key, out Reading, out ErrorResponse)

        /// <summary>
        /// The transparency software of the test format.
        /// </summary>
        private static Boolean VerifyMeterValue(EVTalerSignedMeterValue                        Value,
                                                MeasurementPublicKey                           Key,
                                                [NotNullWhen(true)]  out EVTalerMeterReading?  Reading,
                                                [NotNullWhen(false)] out String?               ErrorResponse)
        {

            Reading = null;

            if (Value.EncodingMethod != Encoding_)
            {
                ErrorResponse = $"Unknown format '{Value.EncodingMethod}'!";
                return false;
            }

            var data      = (JObject) POIJSON.Read(Encoding.UTF8.GetString(Convert.FromBase64String(Value.SignedMeterData)));
            var payload   = data["payload"]!.Value<String>()!;

            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Key.Key.AsSpan(), out _);

            if (!key.VerifyData(Encoding.UTF8.GetBytes(payload), Convert.FromBase64String(data["signature"]!.Value<String>()!), HashAlgorithmName.SHA256))
            {
                ErrorResponse = "Invalid signature!";
                return false;
            }

            var reading    = (JObject) POIJSON.Read(payload);

            Reading        = new EVTalerMeterReading(reading["serial"]!.Value<String>()!,
                                                     DateTimeOffset.Parse(reading["time"]!.Value<String>()!, CultureInfo.InvariantCulture),
                                                     Decimal.Parse(reading["kWh"]!.Value<String>()!, CultureInfo.InvariantCulture));
            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region (class) FakeMerchant

        /// <summary>
        /// The instance of DE*GEF at a GNU Taler merchant backend, as far as the backend of EV Taler sessions asks it: orders
        /// with their contract terms as the backend completes them, their status with long polling, payments made by the
        /// test, and refunds.
        /// </summary>
        private sealed class FakeMerchant(String MerchantPublicKey = MerchantKey) : HttpMessageHandler
        {

            public sealed class Order(String OrderId, String Token, JObject ContractTerms)
            {
                public String                ID             { get; } = OrderId;
                public String                Token          { get; } = Token;
                public JObject               ContractTerms  { get; } = ContractTerms;
                public TaskCompletionSource  Paid           { get; } = new (TaskCreationOptions.RunContinuationsAsynchronously);
                public Decimal               Refunded       { get; set; }
            }

            public ConcurrentDictionary<String, Order>  Orders         { get; } = new ();
            public ConcurrentQueue<String>              Requests       { get; } = new ();
            public Boolean                              Down           { get; set; }

            /// <summary>
            /// Throws on every read of an order, as a client failing beyond what it catches would.
            /// </summary>
            public Boolean                              ThrowOnRead    { get; set; }

            /// <summary>
            /// Changes the contract terms of the orders it makes from now on, as a merchant backend configured otherwise
            /// than the operator's evTaler, or a relay changing them, would.
            /// </summary>
            public Action<JObject>?                     Tamper         { get; set; }

            public void Pay(String OrderId)
                => Orders[OrderId].Paid.TrySetResult();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage  Request,
                                                                         CancellationToken   CancellationToken)
            {

                var path = Request.RequestUri!.AbsolutePath;

                Requests.Enqueue($"{Request.Method} {Request.RequestUri.PathAndQuery}");

                if (Down)
                    return Answer(HttpStatusCode.BadGateway, new JObject(new JProperty("code", 1), new JProperty("hint", "down")));

                if (ThrowOnRead && Request.Method == HttpMethod.Get)
                    throw new InvalidOperationException("The read broke at 10.0.0.9:9966.");

                if (Request.Headers.Authorization?.ToString() != "Bearer " + AccessToken)
                    return Answer(HttpStatusCode.Unauthorized, new JObject(new JProperty("code", 2), new JProperty("hint", "token")));

                const String prefix = "/instances/de-gef/private/orders";

                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                    return Answer(HttpStatusCode.NotFound, new JObject(new JProperty("code", 3)));

                var rest = path[prefix.Length..].Trim('/');

                #region POST private/orders

                if (Request.Method == HttpMethod.Post && rest.Length == 0)
                {

                    var body      = JObject.Parse(await Request.Content!.ReadAsStringAsync(CancellationToken));
                    var order     = (JObject) body["order"]!;
                    var orderId   = order["order_id"]!.Value<String>()!;
                    var now       = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var payBy     = order["pay_deadline"]!["t_s"]!.Value<Int64>();
                    var delay     = body["refund_delay"]!["d_us"]!.Value<Int64>() / 1_000_000L;
                    var currency  = order["amount"]!.Value<String>()!.Split(':')[0];

                    var terms     = (JObject) order.DeepClone();
                    terms["timestamp"]               = new JObject(new JProperty("t_s", now));
                    terms["refund_deadline"]         = new JObject(new JProperty("t_s", payBy + delay));
                    terms["wire_transfer_deadline"]  = new JObject(new JProperty("t_s", payBy + delay + 86400));
                    terms["max_fee"]                 = $"{currency}:0.10";
                    terms["merchant_pub"]            = MerchantPublicKey;
                    terms["merchant_base_url"]       = MerchantURL;
                    terms["merchant"]                = new JObject(new JProperty("name", "GraphDefined"));
                    terms["h_wire"]                  = "ABCD";
                    terms["wire_method"]             = "iban";
                    terms["exchanges"]               = new JArray(new JObject(new JProperty("url",        EURExchangeURL),
                                                                              new JProperty("priority",   1024),
                                                                              new JProperty("master_pub", EURExchangeKey)));

                    Tamper?.Invoke(terms);

                    Orders[orderId] = new Order(orderId, "CLAIM" + orderId.Length, terms);

                    return Answer(HttpStatusCode.OK, new JObject(new JProperty("order_id", orderId),
                                                                 new JProperty("token",    Orders[orderId].Token)));

                }

                #endregion

                var parts = rest.Split('/');

                if (!Orders.TryGetValue(Uri.UnescapeDataString(parts[0]), out var known))
                    return Answer(HttpStatusCode.NotFound, new JObject(new JProperty("code", 2000)));

                #region GET private/orders/{id}?timeout_ms

                if (Request.Method == HttpMethod.Get && parts.Length == 1)
                {

                    var query = System.Web.HttpUtility.ParseQueryString(Request.RequestUri.Query);

                    if (!known.Paid.Task.IsCompleted && Int64.TryParse(query["timeout_ms"], out var ms) && ms > 0)
                        await Task.WhenAny(known.Paid.Task, Task.Delay(TimeSpan.FromMilliseconds(Math.Min(ms, 5000)), CancellationToken));

                    if (known.Paid.Task.IsCompleted)
                    {
                        var terms = (JObject) known.ContractTerms.DeepClone();
                        terms["nonce"] = "NONCE";
                        return Answer(HttpStatusCode.OK, new JObject(new JProperty("order_status",   "paid"),
                                                                     new JProperty("refunded",       known.Refunded > 0),
                                                                     new JProperty("refund_pending", false),
                                                                     new JProperty("wired",          false),
                                                                     new JProperty("refund_amount",  $"EUR:{known.Refunded.ToString(CultureInfo.InvariantCulture)}"),
                                                                     new JProperty("contract_terms", terms)));
                    }

                    return Answer(HttpStatusCode.OK, new JObject(new JProperty("order_status",          "unpaid"),
                                                                 new JProperty("taler_pay_uri",         $"taler://pay/taler.gef.example/instances/de-gef/{known.ID}/?c={known.Token}"),
                                                                 new JProperty("proto_contract_terms",  known.ContractTerms.DeepClone()),
                                                                 new JProperty("order_status_url",      $"{MerchantURL}orders/{known.ID}")));

                }

                #endregion

                #region POST private/orders/{id}/refund

                if (Request.Method == HttpMethod.Post && parts.Length == 2 && parts[1] == "refund")
                {

                    if (!known.Paid.Task.IsCompleted)
                        return Answer(HttpStatusCode.Conflict, new JObject(new JProperty("code", 2201), new JProperty("hint", "unpaid")));

                    var body   = JObject.Parse(await Request.Content!.ReadAsStringAsync(CancellationToken));
                    var amount = Decimal.Parse(body["refund"]!.Value<String>()!.Split(':')[1], CultureInfo.InvariantCulture);
                    var total  = Decimal.Parse(known.ContractTerms["amount"]!.Value<String>()!.Split(':')[1], CultureInfo.InvariantCulture);

                    if (amount > total)
                        return Answer(HttpStatusCode.Conflict, new JObject(new JProperty("code", 2202), new JProperty("hint", "too much")));

                    known.Refunded = Math.Max(known.Refunded, amount);

                    return Answer(HttpStatusCode.OK, new JObject(new JProperty("taler_refund_uri", $"taler://refund/taler.gef.example/instances/de-gef/{known.ID}/"),
                                                                 new JProperty("h_contract",       "HC")));

                }

                #endregion

                return Answer(HttpStatusCode.MethodNotAllowed, new JObject(new JProperty("code", 4)));

            }

            private static HttpResponseMessage Answer(HttpStatusCode  StatusCode,
                                                      JObject         JSON)

                => new (StatusCode) {
                       Content = new StringContent(JSON.ToString(), Encoding.UTF8, "application/json")
                   };

        }

        #endregion

        #region (class) FakeChargingControl

        /// <summary>
        /// The charging station management system of DE*GEF, as the test plays it.
        /// </summary>
        private sealed class FakeChargingControl : IEVTalerChargingControl
        {

            public String?                                    Busy        { get; set; }
            public String?                                    FailAsked   { get; set; }
            public String?                                    FailStart   { get; set; }
            public ConcurrentQueue<String>                    Calls       { get; } = new ();
            public ConcurrentDictionary<String, IEVTalerChargingEvents> Events { get; } = new ();
            public EVTalerSignedMeterValue?                   EndValue    { get; set; }
            public Int32                                      Asked       => asked;
            public String?                                    FailWebPayments { get; set; }

            /// <summary>
            /// The web payments of the EVSEs, as their WebPaymentsCtrlr is set: a secret of its own for each.
            /// </summary>
            public ConcurrentDictionary<EVSE_Id, EVTalerWebPayments> WebPayments { get; } = new (new Dictionary<EVSE_Id, EVTalerWebPayments> {
                                                                                                     { E1, new EVTalerWebPayments("E1-shared-secret-of-the-test", TimeSpan.FromSeconds(30)) },
                                                                                                     { E2, new EVTalerWebPayments("E2-shared-secret-of-the-test", TimeSpan.FromSeconds(30)) }
                                                                                                 });

            private Int32 asked;

            public Task<EVTalerWebPayments?> WebPaymentsOf(EVSE_Id EVSEId, CancellationToken CancellationToken)
                => FailWebPayments is not null
                       ? throw new InvalidOperationException(FailWebPayments)
                       : Task.FromResult(WebPayments.TryGetValue(EVSEId, out var webPayments) ? webPayments : null);

            /// <summary>
            /// The one-time password the given EVSE gives now, as its station shows it in its secure dynamic QR code.
            /// </summary>
            public String? TOTPOf(EVSE_Id EVSEId, DateTimeOffset? At = null)
                => WebPayments.TryGetValue(EVSEId, out var webPayments)
                       ? TOTPGenerator.GenerateTOTP(webPayments.SharedSecret, webPayments.ValidityTime, webPayments.Length, TOTPTimestamp: At ?? DateTimeOffset.UtcNow).Current
                       : null;

            public Task<String?> WhyNotStart(EVSE_Id EVSEId, CancellationToken CancellationToken)
            {
                Interlocked.Increment(ref asked);
                return FailAsked is not null
                           ? throw new InvalidOperationException(FailAsked)
                           : Task.FromResult(Busy);
            }

            public Task<String?> Start(EVSE_Id EVSEId, String SessionId, EVTalerChargingLimit Limit, IEVTalerChargingEvents Events, CancellationToken CancellationToken)
            {
                if (FailStart is not null)
                    throw new InvalidOperationException(FailStart);
                Calls.Enqueue($"start {EVSEId} {Limit}");
                this.Events[SessionId] = Events;
                return Task.FromResult<String?>(null);
            }

            public Task RaiseLimit(String SessionId, EVTalerChargingLimit Limit, CancellationToken CancellationToken)
            {
                Calls.Enqueue($"limit {Limit}");
                return Task.CompletedTask;
            }

            public Task Stop(String SessionId, CancellationToken CancellationToken)
            {
                Calls.Enqueue("stop");
                return Events[SessionId].Ended(SessionId, EndValue, EVTalerStopReasons.Driver);
            }

        }

        #endregion

        #region (class) Hub

        /// <summary>
        /// A POI server serving the history over HTTP with the offers of the backend of DE*GEF.
        /// </summary>
        private sealed class Hub : IAsyncDisposable
        {

            public RoamingNetworkHistory  History    { get; }
            public HTTPServer             Server     { get; }
            public POI_API                POIAPI     { get; }
            public FakeMerchant           Merchant   { get; }
            public FakeChargingControl    Control    { get; } = new ();
            public EVTalerStepBackend     Backend    { get; }
            public EVTalerOffersAPI       Offers     { get; }
            public HttpClient             Client     { get; }
            public ConcurrentQueue<String> Errors    { get; } = new ();

            private Hub(RoamingNetworkHistory History, HTTPServer Server, POI_API POIAPI, FakeMerchant Merchant)
            {

                this.History   = History;
                this.Server    = Server;
                this.POIAPI    = POIAPI;
                this.Merchant  = Merchant;

                var (privateKey, publicKey) = TestParties.Key(TestParties.Party(GEF));

                this.Backend   = new EVTalerStepBackend(RN,
                                                        GEF,
                                                        new TalerMerchantClient(URL.Parse(MerchantURL), AccessToken, Merchant),
                                                        Control,
                                                        VerifyMeterValue,
                                                        privateKey,
                                                        publicKey.Id,
                                                        COSEAlgorithm.ES256);

                this.Backend.OnError += (session, description) => Errors.Enqueue(description);

                this.Offers    = new EVTalerOffersAPI(POIAPI,
                                                      Backend,
                                                      [ History.Head.RoamingNetwork.TrustAnchor() ],
                                                      VerifyMeterValue);

                this.Offers.OnError += (session, description) => Errors.Enqueue(description);

                this.Client    = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{Server.TCPPort}/RNs/rn1/") };

            }

            public static async Task<Hub> Start(FakeMerchant? Merchant = null)
            {

                var history = NewHistory(DateTimeOffset.UtcNow);
                var server  = new HTTPServer(IPAddress: IPv4Address.Localhost, TCPPort: IPPort.Zero, AutoStart: true);
                var api     = new POI_API(server);

                api.AddRoamingNetworkHistory(history);

                await Task.CompletedTask;

                return new Hub(history, server, api, Merchant ?? new FakeMerchant());

            }

            /// <summary>
            /// Ask for a session; as the client a trusted proxy names in X-Client, if given.
            /// </summary>
            public async Task<(HttpStatusCode Status, JObject JSON)> Ask(EVSE_Id EVSEId, String Body, String ContentType = "application/json", String? Client = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"EVSEs/{EVSEId}/evTaler/sessions") {
                                        Content = new StringContent(Body, Encoding.UTF8, ContentType)
                                    };
                if (Client is not null)
                    request.Headers.Add("X-Client", Client);
                using var response = await this.Client.SendAsync(request);
                return (response.StatusCode, (JObject) POIJSON.Read(await response.Content.ReadAsStringAsync()));
            }

            /// <summary>
            /// Ask for a session with the one-time password the EVSE gives now, as a driver at it reads it, unless another
            /// one is given, or none (NoTOTP).
            /// </summary>
            public Task<(HttpStatusCode Status, JObject JSON)> Ask(EVSE_Id EVSEId, Decimal Quantity = 5, String Unit = "kWh", String Exchange = EURExchangeKey, String? Cap = null, String? Client = null, String? TOTP = null, Boolean NoTOTP = false)
            {

                var json = new JObject(new JProperty("exchange", Exchange),
                                       new JProperty("step",     new JObject(new JProperty("quantity", Quantity.ToString(CultureInfo.InvariantCulture)),
                                                                             new JProperty("unit",     Unit))));

                if (Cap is not null)
                    json.Add("cap", Cap);

                if (!NoTOTP && (TOTP ?? Control.TOTPOf(EVSEId)) is String totp)
                    json.AddFirst(new JProperty("totp", totp));

                return Ask(EVSEId, json.ToString(), Client: Client);

            }

            /// <summary>
            /// The events after the given number, waiting up to the given time for one.
            /// </summary>
            public async Task<(HttpStatusCode Status, JObject JSON)> Events(String SessionId, String? Secret, UInt64 After = 0, Int32 TimeoutMs = 0)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"evTaler/sessions/{SessionId}/events?after={After}&timeout_ms={TimeoutMs}");
                if (Secret is not null)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
                using var response = await Client.SendAsync(request);
                return (response.StatusCode, (JObject) POIJSON.Read(await response.Content.ReadAsStringAsync()));
            }

            /// <summary>
            /// Read the events after those seen until one of the given type comes, at most a few seconds; all events read
            /// so far, added to those seen.
            /// </summary>
            public async Task<List<JObject>> Until(String SessionId, String Secret, String Type, List<JObject> Seen)
            {

                var from      = Seen.Count;
                var deadline  = DateTimeOffset.UtcNow.AddSeconds(15);

                while (DateTimeOffset.UtcNow < deadline)
                {

                    if (Seen.Skip(from).Any(json => json["type"]!.Value<String>() == Type))
                        return Seen;

                    var (status, json) = await Events(SessionId, Secret, (UInt64) Seen.Count, 2000);

                    Assert.That(status, Is.EqualTo(HttpStatusCode.OK), json.ToString());

                    Seen.AddRange(((JArray) json["events"]!).OfType<JObject>());

                }

                Assert.Fail($"No '{Type}' event came: {String.Join(", ", Seen.Select(json => json["type"]))}; errors: {String.Join(" | ", Errors)}");
                return Seen;

            }

            public async Task Stop(String SessionId, String Secret)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"evTaler/sessions/{SessionId}/stop");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
                using var response = await Client.SendAsync(request);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            }

            public VerifiedChargingStation Station()
            {
                Assert.That(History.TryGetChargingStationProof(E1, out var proof, out var proofError), Is.True, proofError);
                Assert.That(VerifiedChargingStation.TryVerify(History.Head.RoamingNetwork.TrustAnchor(), proof!, out var station, out var verifyError, EVSEId: E1.ToString()), Is.True, verifyError);
                return station!;
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await POIAPI.DisposeAsync();
                await Server.DisposeAsync();
            }

        }

        #endregion


        #region OffersURL_is_written_as_read_and_left_out_when_none()

        /// <summary>
        /// The offersURL of a merchant: written as read, HTTPS and ending in '/', left out when none is given, so that a
        /// merchant without it is written as before, byte for byte.
        /// </summary>
        [Test]
        public void OffersURL_is_written_as_read_and_left_out_when_none()
        {

            var exchange  = new EVTalerExchange(EURExchangeKey, URL.Parse(EURExchangeURL), Currency.EUR, new ImmutableI18NString([ new I18NPair(Languages.en, "Example Exchange") ]));
            var without   = new EVTalerMerchant(URL.Parse(MerchantURL), MerchantKey, [ exchange ]);
            var with      = new EVTalerMerchant(URL.Parse(MerchantURL), MerchantKey, [ exchange ], URL.Parse("https://poi.gef.example/RNs/rn1/"));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(without.ToJSON().ToString(Newtonsoft.Json.Formatting.None),
                            Is.EqualTo("{\"@context\":\"https://open.charging.cloud/contexts/wwcp/roamingNetwork/evTalerMerchant/v1\"," +
                                       "\"merchantBaseURL\":\"https://taler.gef.example/instances/de-gef/\"," +
                                       "\"merchantPublicKey\":\"" + MerchantKey + "\"," +
                                       "\"exchanges\":[{\"masterPublicKey\":\"" + EURExchangeKey + "\",\"baseURL\":\"https://exchange.example.eu/\",\"currency\":\"EUR\",\"name\":{\"en\":\"Example Exchange\"}}]}"));

                Assert.That(with.ToJSON()["offersURL"]?.Value<String>(),  Is.EqualTo("https://poi.gef.example/RNs/rn1/"));

                Assert.That(EVTalerMerchant.TryParse(with.ToJSON(), out var read, out var error),  Is.True, error);
                Assert.That(read!.OffersURL?.ToString(),                                         Is.EqualTo("https://poi.gef.example/RNs/rn1/"));
                Assert.That(read.ToJSON().ToString(),                                             Is.EqualTo(with.ToJSON().ToString()));

                Assert.That(EVTalerMerchant.TryParse(without.ToJSON(), out var readWithout, out error),  Is.True, error);
                Assert.That(readWithout!.OffersURL,                                                     Is.Null);

                foreach (var invalid in new JToken[] { "http://poi.gef.example/RNs/rn1/", "https://poi.gef.example/RNs/rn1", JValue.CreateNull(), 42 })
                {
                    var json = with.ToJSON();
                    json["offersURL"] = invalid;
                    Assert.That(EVTalerMerchant.TryParse(json, out _, out _), Is.False, $"offersURL {invalid.ToString(Newtonsoft.Json.Formatting.None)} is refused");
                }

                Assert.That(() => new EVTalerMerchant(URL.Parse(MerchantURL), MerchantKey, [ exchange ], URL.Parse("https://poi.gef.example/RNs/rn1")),
                            Throws.ArgumentException);

            }

        }

        #endregion

        #region A_session_is_paid_in_steps_charged_and_settled()

        /// <summary>
        /// A driver asks for a session in steps of 5 kWh. Step 1 is offered, 0.50 € flat fee and 5 kWh at 0.65 €/kWh; paid,
        /// charging starts limited to 5 kWh; the station gives its signed start value; at 4 kWh step 2 is offered, naming
        /// the start value; paid, the limit is raised to 10 kWh; the driver stops at 7.5 kWh, the station gives its signed
        /// end value; the session costs 5.38 €, 7.00 € were paid, 1.62 € are refunded from step 2. The app checks every
        /// step and the settlement statement as phase 2 does.
        /// </summary>
        [Test]
        public async Task A_session_is_paid_in_steps_charged_and_settled()
        {

            await using var hub = await Hub.Start();

            var (status, started) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            var sessionId  = started["sessionId"]!.Value<String>()!;
            var secret     = started["secret"]!.Value<String>()!;
            var offer1     = (JObject) started["offer"]!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(started["events"]!.Value<String>(),            Is.EqualTo($"/RNs/rn1/evTaler/sessions/{sessionId}/events"));
                Assert.That(offer1["step"]!.Value<Int32>(),                Is.EqualTo(1));
                Assert.That(offer1["amount"]!.Value<String>(),             Is.EqualTo("EUR:3.75"));
                Assert.That(offer1["talerPayURI"]!.Value<String>(),        Does.StartWith("taler://pay/taler.gef.example/instances/de-gef/"));
                Assert.That(Convert.FromBase64String(Base64Of(sessionId)), Has.Length.EqualTo(16));
                Assert.That(Convert.FromBase64String(Base64Of(secret)),    Has.Length.EqualTo(32));
            }

            var seen = new List<JObject>();

            hub.Merchant.Pay(offer1["orderId"]!.Value<String>()!);
            await hub.Until(sessionId, secret, "paid", seen);

            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            var events = hub.Control.Events[sessionId];
            var t0     = DateTimeOffset.UtcNow.AddMinutes(-30);

            // Delivered before the station gave its signed start value: step 2 waits for it.
            await events.Delivered(sessionId, 4m);
            await Task.Delay(300);
            Assert.That((await hub.Events(sessionId, secret, 2)).JSON["events"],  Is.Empty);

            await events.Started  (sessionId, MeterValue(1000m, t0));

            await hub.Until(sessionId, secret, "offer", seen);

            var offer2 = seen.Last(json => json["type"]!.Value<String>() == "offer");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),  Is.EqualTo(new[] { "offer", "paid", "meterValue", "offer" }));
                Assert.That(seen.Select(json => json["seq"]!.Value<Int32>()),     Is.EqualTo(new[] { 1, 2, 3, 4 }));
                Assert.That(offer2["step"]!.Value<Int32>(),                       Is.EqualTo(2));
                Assert.That(offer2["amount"]!.Value<String>(),                    Is.EqualTo("EUR:3.25"));
                Assert.That(offer2["covers"]!.ToString(Newtonsoft.Json.Formatting.None), Does.Contain("\"from\":\"5\"").And.Contain("\"to\":\"10\""));
            }

            hub.Merchant.Pay(offer2["orderId"]!.Value<String>()!);
            await hub.Until(sessionId, secret, "paid", seen);
            await WaitFor(() => hub.Control.Calls.Contains("limit 10 kWh"));

            hub.Control.EndValue = MeterValue(1007.5m, t0.AddMinutes(25));
            await hub.Stop(sessionId, secret);

            await hub.Until(sessionId, secret, "settlement", seen);

            var settlement  = seen.Last();
            var statement   = (JObject) settlement["statement"]!;
            var refunds     = (JArray)  settlement["refunds"]!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),  Is.EqualTo(new[] { "offer", "paid", "meterValue", "offer", "paid", "meterValue", "stopped", "settlement" }));
                Assert.That(hub.Control.Calls,                                    Is.EqualTo(new[] { "start DE*GEF*E1*1 5 kWh", "limit 10 kWh", "stop" }));
                Assert.That(seen[6]["reason"]!.Value<String>(),                   Is.EqualTo(EVTalerStopReasons.Driver));
                Assert.That(statement["price"]!.Value<String>(),                  Is.EqualTo("5.38"));
                Assert.That(statement["paid"]!.Value<String>(),                   Is.EqualTo("7.00"));
                Assert.That(statement["refunded"]!.Value<String>(),               Is.EqualTo("1.62"));
                Assert.That(refunds,                                              Has.Count.EqualTo(1));
                Assert.That(refunds[0]["orderId"]!.Value<String>(),               Is.EqualTo(offer2["orderId"]!.Value<String>()));
                Assert.That(refunds[0]["amount"]!.Value<String>(),                Is.EqualTo("EUR:1.62"));
                Assert.That(refunds[0]["talerRefundURI"]!.Value<String>(),        Does.StartWith("taler://refund/"));
                Assert.That(hub.Merchant.Orders[offer2["orderId"]!.Value<String>()!].Refunded,  Is.EqualTo(1.62m));
                Assert.That(hub.Errors,                                           Is.Empty);
            }

            #region The app checks every step and the settlement, as phase 2 does

            var station = hub.Station();
            var steps   = new List<EVTalerVerifiedStep>();

            foreach (var offer in seen.Where(json => json["type"]!.Value<String>() == "offer"))
            {
                Assert.That(EVTalerContractTerms.TryParse(offer["contractTerms"], out var terms, out var termsError),  Is.True, termsError);
                Assert.That(EVTalerPayURI.TryParse(offer["talerPayURI"]!.Value<String>(), out var payURI, out var uriError),  Is.True, uriError);
                Assert.That(terms!.TryVerify(station, hub.History.PriceStatementsOf(E1), steps.LastOrDefault(), VerifyMeterValue, out var verified, out var verifyError, payURI),  Is.True, verifyError);
                steps.Add(verified!);
            }

            Assert.That(EVTalerSettlement.TryParse(statement, out var parsed, out var parseError),                       Is.True, parseError);
            Assert.That(parsed!.TryVerify(station, steps, VerifyMeterValue, out var verification, out var settleError),  Is.True, settleError);

            #endregion

            Assert.That((await hub.Events(sessionId, secret, 8)).JSON["ended"]!.Value<Boolean>(),  Is.True);

        }

        #endregion

        #region Sessions_are_refused_where_they_are_not_made()

        /// <summary>
        /// 415 without JSON, 400 for a request it does not read, 404 where the EVSE offers no EV Taler, 422 for a step or an
        /// exchange not accepted, with the steps that are, 409 where the EVSE takes no session now or has one already; and a
        /// session is read with its secret only.
        /// </summary>
        [Test]
        public async Task Sessions_are_refused_where_they_are_not_made()
        {

            await using var hub = await Hub.Start();

            using (Assert.EnterMultipleScope())
            {

                Assert.That((await hub.Ask(E1, "{}", "text/plain")).Status,                                     Is.EqualTo(HttpStatusCode.UnsupportedMediaType));
                Assert.That((await hub.Ask(E1, "{\"exchange\":\"x\"}")).Status,                                 Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That((await hub.Ask(E1, Quantity: 0)).Status,                                            Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That((await hub.Ask(EVSE_Id.Parse("DE*GEF*E9*9"))).Status,                               Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That((await hub.Ask(E1, Exchange: OtherKey)).Status,                                     Is.EqualTo(HttpStatusCode.UnprocessableEntity));

                var (status, json) = await hub.Ask(E1, Quantity: 3);

                Assert.That(status,                                                                              Is.EqualTo(HttpStatusCode.UnprocessableEntity));
                Assert.That(((JArray) json["acceptedSteps"]!).Select(step => step["unit"]!.Value<String>()),    Is.All.EqualTo("kWh"));

                Assert.That((await hub.Ask(E1, Quantity: 15, Unit: "min")).Status,                              Is.EqualTo(HttpStatusCode.UnprocessableEntity));
                Assert.That((await hub.Ask(E1, Cap: "2.00")).Status,                                            Is.EqualTo(HttpStatusCode.UnprocessableEntity));

                hub.Control.Busy = "No vehicle is plugged in.";
                Assert.That((await hub.Ask(E1)).Status,                                                         Is.EqualTo(HttpStatusCode.Conflict));
                hub.Control.Busy = null;

                hub.Merchant.Down = true;
                Assert.That((await hub.Ask(E1)).Status,                                                         Is.EqualTo(HttpStatusCode.BadGateway));
                Assert.That(hub.Offers.Sessions,                                                                Is.Empty);
                hub.Merchant.Down = false;

                (status, json) = await hub.Ask(E1);
                Assert.That(status,                                                                              Is.EqualTo(HttpStatusCode.Created), json.ToString());
                Assert.That((await hub.Ask(E1)).Status,                                                         Is.EqualTo(HttpStatusCode.Conflict));

                hub.Offers.MaxOpenSessionsPerClient = 1;
                Assert.That((await hub.Ask(E2)).Status,                                                         Is.EqualTo(HttpStatusCode.TooManyRequests));

                var sessionId = json["sessionId"]!.Value<String>()!;
                Assert.That((await hub.Events(sessionId, null)).Status,                                         Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That((await hub.Events(sessionId, "wrong")).Status,                                      Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That((await hub.Events("unknown", "wrong")).Status,                                      Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That((await hub.Events(sessionId, json["secret"]!.Value<String>())).Status,              Is.EqualTo(HttpStatusCode.OK));

            }

        }

        #endregion

        #region An_offer_of_another_merchant_is_not_relayed()

        /// <summary>
        /// A backend whose merchant instance signs with another key than the operator's evTaler names: its offer of step 1
        /// fails the check of the server, is not relayed, and the session is not started (502).
        /// </summary>
        [Test]
        public async Task An_offer_of_another_merchant_is_not_relayed()
        {

            await using var hub = await Hub.Start(new FakeMerchant(OtherKey));

            var (status, json) = await hub.Ask(E1);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(status,                                    Is.EqualTo(HttpStatusCode.BadGateway), json.ToString());
                Assert.That(json["description"]!.Value<String>(),      Does.Contain("refused").And.Contain(OtherKey));
                Assert.That(json["sessionId"],                         Is.Null);
                Assert.That(hub.Offers.Sessions,                       Is.Empty);
            }

        }

        #endregion

        #region A_step_not_paid_ends_the_session()

        /// <summary>
        /// Step 1 not paid by its deadline: the session ends unpaid, nothing is charged and nothing refunded, and the EVSE
        /// takes the next session.
        /// </summary>
        [Test]
        public async Task A_step_not_paid_ends_the_session()
        {

            await using var hub = await Hub.Start();

            hub.Backend.FirstPayDeadline = TimeSpan.FromSeconds(2);

            var (status, started) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            var seen = await hub.Until(started["sessionId"]!.Value<String>()!, started["secret"]!.Value<String>()!, "settlement", []);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),   Is.EqualTo(new[] { "offer", "unpaid", "stopped", "settlement" }));
                Assert.That(seen[2]["reason"]!.Value<String>(),                    Is.EqualTo(EVTalerStopReasons.Unpaid));
                Assert.That(seen[3]["statement"],                                  Is.Null);
                Assert.That((JArray) seen[3]["refunds"]!,                          Is.Empty);
                Assert.That(hub.Control.Calls,                                     Is.Empty);
                Assert.That((await hub.Ask(E1)).Status,                            Is.EqualTo(HttpStatusCode.Created));
            }

        }

        #endregion

        #region Without_the_end_value_every_step_is_refunded_in_full()

        /// <summary>
        /// The station ends the session without a signed meter value at the end: the session has no price by the tariff,
        /// there is no settlement statement, and every step paid is refunded in full (concepts/EVTaler.md, 5.4).
        /// </summary>
        [Test]
        public async Task Without_the_end_value_every_step_is_refunded_in_full()
        {

            await using var hub = await Hub.Start();

            var (_, started)  = await hub.Ask(E1);
            var sessionId     = started["sessionId"]!.Value<String>()!;
            var secret        = started["secret"]!.Value<String>()!;
            var orderId       = started["offer"]!["orderId"]!.Value<String>()!;

            hub.Merchant.Pay(orderId);
            var seen = await hub.Until(sessionId, secret, "paid", []);

            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            await hub.Control.Events[sessionId].Started(sessionId, MeterValue(2000m, DateTimeOffset.UtcNow.AddMinutes(-5)));
            await hub.Control.Events[sessionId].Ended  (sessionId, null, EVTalerStopReasons.Limit);

            await hub.Until(sessionId, secret, "settlement", seen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),   Is.EqualTo(new[] { "offer", "paid", "meterValue", "stopped", "settlement" }));
                Assert.That(seen[3]["reason"]!.Value<String>(),                    Is.EqualTo(EVTalerStopReasons.Limit));
                Assert.That(seen[4]["statement"],                                  Is.Null);
                Assert.That(seen[4]["refunds"]![0]!["amount"]!.Value<String>(),    Is.EqualTo("EUR:3.75"));
                Assert.That(hub.Merchant.Orders[orderId].Refunded,                 Is.EqualTo(3.75m));
                Assert.That(hub.Errors,                                            Has.Some.Contains("refunded in full"));
            }

        }

        #endregion


        #region A_price_a_decimal_does_not_hold_is_refunded_in_full_and_no_amount_offered()

        /// <summary>
        /// A step whose amount, here for its reserve, can not be calculated is not offered; a session whose signed meter
        /// values give a price that can not be calculated, or an energy, is refunded in full as one without a price, and its
        /// EVSE takes the next one.
        /// </summary>
        [TestCase("0",   "its price is not calculated: The price of the session exceeds the range it can be calculated in!")]
        [TestCase("-1",  "the energy between the signed meter values exceeds the range of a decimal")]
        public async Task A_price_a_decimal_does_not_hold_is_refunded_in_full_and_no_amount_offered(String StartEnergy, String Reason)
        {

            await using var hub = await Hub.Start();

            var reserve           = hub.Backend.Reserve;
            hub.Backend.Reserve   = Decimal.MaxValue;
            var (status, refused) = await hub.Ask(E1);
            hub.Backend.Reserve   = reserve;

            Assert.That(status,                                            Is.EqualTo(HttpStatusCode.UnprocessableEntity), refused.ToString());
            Assert.That(refused["description"]!.Value<String>(),           Is.EqualTo("The amount of step 1, 0 to 5 kWh, exceeds the range it can be calculated in!"));

            var (_, started)      = await hub.Ask(E1);
            var sessionId         = started["sessionId"]!.Value<String>()!;
            var secret            = started["secret"]!.Value<String>()!;
            var orderId           = started["offer"]!["orderId"]!.Value<String>()!;

            hub.Merchant.Pay(orderId);
            var seen              = await hub.Until(sessionId, secret, "paid", []);

            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            await hub.Control.Events[sessionId].Started(sessionId, MeterValue(Decimal.Parse(StartEnergy, CultureInfo.InvariantCulture), DateTimeOffset.UtcNow.AddMinutes(-5)));
            await hub.Control.Events[sessionId].Ended  (sessionId, MeterValue(Decimal.MaxValue, DateTimeOffset.UtcNow), EVTalerStopReasons.Limit);

            await hub.Until(sessionId, secret, "settlement", seen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen[^1]["statement"],                         Is.Null);
                Assert.That(hub.Merchant.Orders[orderId].Refunded,         Is.EqualTo(3.75m));
                Assert.That(hub.Errors,                                    Has.Some.Contains(Reason));
                Assert.That((await hub.Ask(E1)).Status,                    Is.EqualTo(HttpStatusCode.Created));
            }

        }

        #endregion

        #region A_later_offer_failing_a_check_is_not_relayed_and_ends_the_session(What)

        /// <summary>
        /// The merchant backend makes step 2 at another price than the tariff's, or naming another signed meter value at
        /// the start than the station gave: the server does not relay it, tells "refused", and stops charging; the session
        /// is settled by what step 1 paid for.
        /// </summary>
        [TestCase("amount",          "9.99")]
        [TestCase("startMeterValue", "another signed meter value at the start")]
        public async Task A_later_offer_failing_a_check_is_not_relayed_and_ends_the_session(String What, String Refusal)
        {

            await using var hub = await Hub.Start();

            var (_, started)  = await hub.Ask(E1);
            var sessionId     = started["sessionId"]!.Value<String>()!;
            var secret        = started["secret"]!.Value<String>()!;
            var orderId       = started["offer"]!["orderId"]!.Value<String>()!;
            var seen          = new List<JObject>();
            var t0            = DateTimeOffset.UtcNow.AddMinutes(-20);

            hub.Merchant.Pay(orderId);
            await hub.Until(sessionId, secret, "paid", seen);
            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            hub.Merchant.Tamper   = What == "amount"
                                        ? terms => terms["amount"] = "EUR:9.99"
                                        : terms => terms["extra"]!["wwcp"]!["startMeterValue"] = MeterValue(3000.5m, t0).ToJSON();
            hub.Control.EndValue  = MeterValue(3004.2m, t0.AddMinutes(10));

            await hub.Control.Events[sessionId].Started  (sessionId, MeterValue(3000m, t0));
            await hub.Control.Events[sessionId].Delivered(sessionId, 4.2m);

            await hub.Until(sessionId, secret, "settlement", seen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),   Is.EqualTo(new[] { "offer", "paid", "meterValue", "refused", "meterValue", "stopped", "settlement" }));
                Assert.That(seen[3]["step"]!.Value<Int32>(),                       Is.EqualTo(2));
                Assert.That(seen[3]["description"]!.Value<String>(),               Does.Contain(Refusal));
                Assert.That(hub.Control.Calls,                                     Is.EqualTo(new[] { "start DE*GEF*E1*1 5 kWh", "stop" }));
                Assert.That(seen[6]["statement"]!["price"]!.Value<String>(),       Is.EqualTo("3.23"));
                Assert.That(seen[6]["refunds"]![0]!["amount"]!.Value<String>(),    Is.EqualTo("EUR:0.52"));
                Assert.That(hub.Merchant.Orders[orderId].Refunded,                 Is.EqualTo(0.52m));
            }

        }

        #endregion

        #region The_cap_of_the_driver_ends_the_steps()

        /// <summary>
        /// A cap of 5.00 EUR: step 1 costs 3.75 EUR, step 2 would bring it to 7.00 EUR, and is not offered; the station ends
        /// at the limit of step 1, which is told as the cap.
        /// </summary>
        [Test]
        public async Task The_cap_of_the_driver_ends_the_steps()
        {

            await using var hub = await Hub.Start();

            var (status, started) = await hub.Ask(E1, Cap: "5.00");

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            var sessionId     = started["sessionId"]!.Value<String>()!;
            var secret        = started["secret"]!.Value<String>()!;
            var seen          = new List<JObject>();
            var t0            = DateTimeOffset.UtcNow.AddMinutes(-20);

            hub.Merchant.Pay(started["offer"]!["orderId"]!.Value<String>()!);
            await hub.Until(sessionId, secret, "paid", seen);
            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            await hub.Control.Events[sessionId].Started  (sessionId, MeterValue(500m, t0));
            await hub.Control.Events[sessionId].Delivered(sessionId, 4.5m);
            await hub.Control.Events[sessionId].Ended    (sessionId, MeterValue(505m, t0.AddMinutes(12)), EVTalerStopReasons.Limit);

            await hub.Until(sessionId, secret, "settlement", seen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),   Is.EqualTo(new[] { "offer", "paid", "meterValue", "meterValue", "stopped", "settlement" }));
                Assert.That(seen[4]["reason"]!.Value<String>(),                    Is.EqualTo(EVTalerStopReasons.Cap));
                Assert.That(seen[5]["statement"]!["price"]!.Value<String>(),       Is.EqualTo("3.75"));
                Assert.That((JArray) seen[5]["refunds"]!,                          Is.Empty);
                Assert.That(hub.Merchant.Orders,                                   Has.Count.EqualTo(1));
            }

        }

        #endregion

        #region The_limits_count_a_client_as_the_heavy_reads_do()

        /// <summary>
        /// The open sessions of a client are counted as the POI API counts its heavy reads (E2): by the address a trusted
        /// proxy names, not the proxy's, an IPv6 one by its /64; and a session settled counts no more.
        /// </summary>
        [Test]
        public async Task The_limits_count_a_client_as_the_heavy_reads_do()
        {

            await using var hub = await Hub.Start();

            hub.POIAPI.ClientAddressOf           = request => request.GetHeaderField("X-Client") is String client ? System.Net.IPAddress.Parse(client) : null;
            hub.Offers.MaxOpenSessionsPerClient  = 1;
            hub.Backend.FirstPayDeadline         = TimeSpan.FromSeconds(2);

            var (status, first) = await hub.Ask(E1, Client: "2001:db8:1:1::1");

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), first.ToString());

            using (Assert.EnterMultipleScope())
            {
                Assert.That((await hub.Ask(E2, Client: "2001:db8:1:1::2")).Status,  Is.EqualTo(HttpStatusCode.TooManyRequests));
                Assert.That((await hub.Ask(E2, Client: "2001:db8:1:2::1")).Status,  Is.EqualTo(HttpStatusCode.Created));
                Assert.That(hub.Offers.Sessions.Select(session => session.Client),   Is.EquivalentTo(new[] { "2001:db8:1:1::/64", "2001:db8:1:2::/64" }));
            }

            // Step 1 of the first not paid: settled, it counts no more, and its EVSE takes the next session.
            await hub.Until(first["sessionId"]!.Value<String>()!, first["secret"]!.Value<String>()!, "settlement", []);

            Assert.That((await hub.Ask(E1, Client: "2001:db8:1:1::2")).Status,      Is.EqualTo(HttpStatusCode.Created));

        }

        #endregion

        #region Starting_a_session_takes_a_heavy_read_after_the_limits()

        /// <summary>
        /// Proving the station of a session asked for takes one of the heavy reads its client may make; a start the limits
        /// refuse before takes none (E2).
        /// </summary>
        [Test]
        public async Task Starting_a_session_takes_a_heavy_read_after_the_limits()
        {

            await using var hub = await Hub.Start();

            hub.POIAPI.MaxHeavyReadsPerMinute = 1;

            var (status, json) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), json.ToString());

            using (Assert.EnterMultipleScope())
            {

                Assert.That((await hub.Ask(E1)).Status,                 Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That((await hub.Ask(E1)).Status,                 Is.EqualTo(HttpStatusCode.Conflict));

                (status, json) = await hub.Ask(E2);

                Assert.That(status,                                     Is.EqualTo(HttpStatusCode.TooManyRequests), json.ToString());
                Assert.That(json["description"]!.Value<String>(),       Does.Contain("heavy reads"));
                Assert.That(hub.POIAPI.HeavyReadsRefused,               Is.EqualTo(1));
                Assert.That(hub.Merchant.Orders,                        Has.Count.EqualTo(1));

            }

        }

        #endregion

        #region What_fails_at_the_operator_is_reported_not_told_to_the_driver()

        /// <summary>
        /// What fails at the merchant backend or the charging station management system is reported with OnError, and the
        /// driver is told that the systems of the operator failed, not what (E4): not started, or stopped by the operator
        /// once step 1 is paid, refunded in full.
        /// </summary>
        [Test]
        public async Task What_fails_at_the_operator_is_reported_not_told_to_the_driver()
        {

            await using var hub = await Hub.Start();

            hub.Merchant.Down = true;
            var (merchantDown, merchantJSON) = await hub.Ask(E1);
            hub.Merchant.Down = false;

            hub.Control.FailAsked = "The database at 10.0.0.5:5432 refused.";
            var (controlFailed, controlJSON) = await hub.Ask(E1);
            hub.Control.FailAsked = null;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(merchantDown,                                    Is.EqualTo(HttpStatusCode.BadGateway));
                Assert.That(merchantJSON["description"]!.Value<String>(),   Is.EqualTo(EVTalerOffersAPI.NotStarted));
                Assert.That(controlFailed,                                   Is.EqualTo(HttpStatusCode.BadGateway));
                Assert.That(controlJSON["description"]!.Value<String>(),    Is.EqualTo(EVTalerOffersAPI.NotStarted));
                Assert.That(hub.Errors,                                      Has.Some.Contains("down"));
                Assert.That(hub.Errors,                                      Has.Some.Contains("10.0.0.5:5432"));
                Assert.That(hub.Offers.Sessions,                             Is.Empty);
            }

            hub.Control.FailStart = "The relay K3 at 10.0.0.6 is stuck.";

            var (status, started) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            var sessionId = started["sessionId"]!.Value<String>()!;
            var secret    = started["secret"]!.Value<String>()!;

            hub.Merchant.Pay(started["offer"]!["orderId"]!.Value<String>()!);

            var seen = await hub.Until(sessionId, secret, "settlement", []);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),  Is.EqualTo(new[] { "offer", "paid", "stopped", "settlement" }));
                Assert.That(seen[2]["reason"]!.Value<String>(),                   Is.EqualTo(EVTalerStopReasons.Operator));
                Assert.That(seen[2]["description"]!.Value<String>(),              Does.Not.Contain("10.0.0.6"));
                Assert.That(seen[3]["refunds"]![0]!["amount"]!.Value<String>(),   Is.EqualTo("EUR:3.75"));
                Assert.That(hub.Errors,                                           Has.Some.Contains("10.0.0.6"));
            }

        }

        #endregion

        #region Sessions_without_a_payment_are_forgotten_soon()

        /// <summary>
        /// A session settled without any step paid is kept KeepUnpaidSessions, one with a step paid KeepSettledSessions;
        /// beyond MaxSessions the settled ones are forgotten, never the open ones; once settled a session keeps neither its
        /// client nor the proof and the price statements, and counts against its client no more (E3).
        /// </summary>
        [Test]
        public async Task Sessions_without_a_payment_are_forgotten_soon()
        {

            await using var hub = await Hub.Start();

            hub.Backend.FirstPayDeadline         = TimeSpan.FromSeconds(2);
            hub.Offers.PurgeInterval             = TimeSpan.Zero;
            hub.Offers.MaxOpenSessionsPerClient  = 1;

            #region A session whose step 1 is not paid, kept as long as KeepUnpaidSessions

            var (status, first) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), first.ToString());

            var firstId      = first["sessionId"]!.Value<String>()!;
            var firstSecret  = first["secret"]!.Value<String>()!;

            await hub.Until(firstId, firstSecret, "settlement", []);

            var settled = hub.Offers.Sessions.Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(settled.SettledAt,                                 Is.Not.Null);
                Assert.That(settled.AnyStepPaid,                               Is.False);
                Assert.That(settled.Client,                                    Is.Null);
                Assert.That(settled.Station,                                   Is.Null);
                Assert.That(settled.PriceStatements,                           Is.Null);
                Assert.That((await hub.Events(firstId, firstSecret)).Status,  Is.EqualTo(HttpStatusCode.OK));
            }

            #endregion

            #region A second session of the client; beyond MaxSessions the settled one is forgotten, not the open one

            var (status2, second) = await hub.Ask(E2);

            Assert.That(status2, Is.EqualTo(HttpStatusCode.Created), second.ToString());

            var secondId      = second["sessionId"]!.Value<String>()!;
            var secondSecret  = second["secret"]!.Value<String>()!;

            hub.Offers.MaxSessions = 1;

            using (Assert.EnterMultipleScope())
            {
                Assert.That((await hub.Events(firstId,  firstSecret)). Status,  Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That((await hub.Events(secondId, secondSecret)).Status,  Is.EqualTo(HttpStatusCode.OK));
            }

            hub.Offers.MaxSessions = EVTalerOffersAPI.DefaultMaxSessions;

            #endregion

            #region The second paid and stopped: kept, though sessions without a payment are not

            hub.Merchant.Pay(second["offer"]!["orderId"]!.Value<String>()!);

            var seen = await hub.Until(secondId, secondSecret, "paid", []);
            await WaitFor(() => hub.Control.Events.ContainsKey(secondId));
            await hub.Stop(secondId, secondSecret);
            await hub.Until(secondId, secondSecret, "settlement", seen);

            hub.Offers.KeepUnpaidSessions = TimeSpan.Zero;
            await Task.Delay(50);

            Assert.That((await hub.Events(secondId, secondSecret)).Status,  Is.EqualTo(HttpStatusCode.OK));

            #endregion

            #region A third whose step 1 is not paid: forgotten once KeepUnpaidSessions passed

            hub.Offers.KeepUnpaidSessions = EVTalerOffersAPI.DefaultKeepUnpaidSessions;

            var (status3, third) = await hub.Ask(E1);

            Assert.That(status3, Is.EqualTo(HttpStatusCode.Created), third.ToString());

            var thirdId      = third["sessionId"]!.Value<String>()!;
            var thirdSecret  = third["secret"]!.Value<String>()!;

            await hub.Until(thirdId, thirdSecret, "settlement", []);

            hub.Offers.KeepUnpaidSessions = TimeSpan.Zero;
            await Task.Delay(50);

            using (Assert.EnterMultipleScope())
            {
                Assert.That((await hub.Events(thirdId,  thirdSecret)). Status,  Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That((await hub.Events(secondId, secondSecret)).Status,  Is.EqualTo(HttpStatusCode.OK));
            }

            #endregion

        }

        #endregion

        #region A_payment_watch_that_fails_still_ends_the_step()

        /// <summary>
        /// The client of the merchant backend throwing while the payment of step 1 is waited for: the step still ends,
        /// taken as unpaid once nothing is known of it UnknownPaymentWait after its deadline, and reported; the session is
        /// settled, and the EVSE takes the next one (E5).
        /// </summary>
        [Test]
        public async Task A_payment_watch_that_fails_still_ends_the_step()
        {

            await using var hub = await Hub.Start();

            hub.Backend.FirstPayDeadline    = TimeSpan.FromSeconds(2);
            hub.Backend.UnknownPaymentWait  = TimeSpan.FromSeconds(2);

            var (status, started) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            // The poll under way ends by the deadline; every read after it throws.
            hub.Merchant.ThrowOnRead = true;

            var seen = await hub.Until(started["sessionId"]!.Value<String>()!, started["secret"]!.Value<String>()!, "settlement", []);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),  Is.EqualTo(new[] { "offer", "unpaid", "stopped", "settlement" }));
                Assert.That(seen[2]["reason"]!.Value<String>(),                   Is.EqualTo(EVTalerStopReasons.Unpaid));
                Assert.That(hub.Errors,                                           Has.Some.Contains("Waiting for the payment of step 1 failed"));
                Assert.That(hub.Errors,                                           Has.Some.Contains("taken as unpaid"));
            }

            hub.Merchant.ThrowOnRead = false;

            Assert.That((await hub.Ask(E1)).Status,                               Is.EqualTo(HttpStatusCode.Created));

        }

        #endregion

        #region A_step_paid_while_the_merchant_backend_was_not_reached_counts()

        /// <summary>
        /// Step 1 paid while the backend did not reach the merchant backend: past its deadline the step is not taken as
        /// unpaid while the merchant backend does not say so, and once reached again its payment counts (E5).
        /// </summary>
        [Test]
        public async Task A_step_paid_while_the_merchant_backend_was_not_reached_counts()
        {

            await using var hub = await Hub.Start();

            hub.Backend.FirstPayDeadline    = TimeSpan.FromSeconds(2);
            hub.Backend.UnknownPaymentWait  = TimeSpan.FromMinutes(1);

            var (status, started) = await hub.Ask(E1);

            Assert.That(status, Is.EqualTo(HttpStatusCode.Created), started.ToString());

            var sessionId  = started["sessionId"]!.Value<String>()!;
            var secret     = started["secret"]!.Value<String>()!;

            // The poll under way ends by the deadline; the ones after it do not reach the merchant backend, until well past it.
            hub.Merchant.Down = true;
            await Task.Delay(TimeSpan.FromSeconds(2.5));
            hub.Merchant.Pay(started["offer"]!["orderId"]!.Value<String>()!);
            await Task.Delay(TimeSpan.FromSeconds(2));
            hub.Merchant.Down = false;

            var seen = await hub.Until(sessionId, secret, "paid", []);
            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));
            await hub.Stop(sessionId, secret);
            await hub.Until(sessionId, secret, "settlement", seen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen.Select(json => json["type"]!.Value<String>()),  Is.EqualTo(new[] { "offer", "paid", "stopped", "settlement" }));
                Assert.That(hub.Control.Calls,                                    Is.EqualTo(new[] { "start DE*GEF*E1*1 5 kWh", "stop" }));
                Assert.That(hub.Errors,                                           Has.Some.Contains("is not known"));
            }

        }

        #endregion


        #region A_session_needs_the_one_time_password_the_EVSE_gives_right_then()

        /// <summary>
        /// Decision D8, E1 of the security review of 2026-11-11: a session is made only with the one-time password the EVSE
        /// gives right then, in the URL of its secure dynamic QR code. Without it, with a wrong one, one of another EVSE or one
        /// too old, the answer is 403 alike: nothing is held, no order made, the charging station management system not
        /// asked, and nothing of the EVSE told, not even whether a vehicle is plugged in. The limits of the client come
        /// first. The check keeps no state: a password is taken again while it is current.
        /// </summary>
        [Test]
        public async Task A_session_needs_the_one_time_password_the_EVSE_gives_right_then()
        {

            await using var hub = await Hub.Start();

            hub.Control.Busy = "No vehicle is plugged in.";

            var validity  = hub.Control.WebPayments[E1].ValidityTime;
            var current   = hub.Control.TOTPOf(E1)!;
            var tooOld    = hub.Control.TOTPOf(E1, DateTimeOffset.UtcNow - 3 * validity)!;
            var refusal   = "The EVSE 'DE*GEF*E1*1' is asked for without the one-time password it gives right now: read its secure dynamic QR code again!";

            var refused   = new List<(String What, HttpStatusCode Status, JObject JSON)>();

            foreach (var (what, totp, none) in new (String, String?, Boolean)[] {
                                                   ("none",            null,                        true),
                                                   ("a wrong one",     "abcdefghijkl",              false),
                                                   ("of another EVSE", hub.Control.TOTPOf(E2),      false),
                                                   ("too old",         tooOld,                      false),
                                                   ("empty",           "",                          false)
                                               })
            {
                var (status, json) = await hub.Ask(E1, TOTP: totp, NoTOTP: none);
                refused.Add((what, status, json));
            }

            var (notText, _)   = await hub.Ask(E1, $"{{\"totp\":5,\"exchange\":\"{EURExchangeKey}\",\"step\":{{\"quantity\":\"5\",\"unit\":\"kWh\"}}}}");

            using (Assert.EnterMultipleScope())
            {

                foreach (var (what, status, json) in refused)
                {
                    Assert.That(status,                                    Is.EqualTo(HttpStatusCode.Forbidden), what);
                    Assert.That(json["description"]?.Value<String>(),      Is.EqualTo(refusal),                  what);
                }

                Assert.That(notText,                                       Is.EqualTo(HttpStatusCode.BadRequest), "a password that is no text");
                Assert.That(hub.Control.Asked,                             Is.Zero, "the charging station management system asked");
                Assert.That(hub.Offers.Sessions,                           Is.Empty);
                Assert.That(hub.Merchant.Orders,                           Is.Empty);

            }

            // With it, the EVSE is told to take no session now; the same password is taken again once it does.
            var (busy, _)      = await hub.Ask(E1, TOTP: current);
            hub.Control.Busy   = null;
            var (created, _)   = await hub.Ask(E1, TOTP: current);

            // Without the password, not even a session held at the EVSE is told.
            var (heldNoTOTP, _) = await hub.Ask(E1, NoTOTP: true);
            var (heldTOTP,   _) = await hub.Ask(E1);

            // The limits of the client come before the password: the client has as many sessions open as it may.
            hub.Offers.MaxOpenSessionsPerClient = 1;
            var (tooMany, _)   = await hub.Ask(E2, NoTOTP: true);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(busy,                                          Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(created,                                       Is.EqualTo(HttpStatusCode.Created), String.Join(" | ", hub.Errors));
                Assert.That(heldNoTOTP,                                    Is.EqualTo(HttpStatusCode.Forbidden), "a session held, without the password");
                Assert.That(heldTOTP,                                      Is.EqualTo(HttpStatusCode.Conflict),  "a session held, with it");
                Assert.That(hub.Control.Asked,                             Is.EqualTo(2));
                Assert.That(tooMany,                                       Is.EqualTo(HttpStatusCode.TooManyRequests));
            }

        }

        #endregion

        #region A_session_without_the_one_time_password_is_forbidden_not_unauthorized()

        /// <summary>
        /// Decision D9: a session asked for without a current one-time password is answered 403, never 401. RFC 9110 lets a
        /// server answer 401 only with a WWW-Authenticate header naming a challenge (15.5.2), an authentication scheme whose
        /// credentials the client sends in its Authorization header; the password is a part of the body, which no scheme
        /// carries. The secret of a session is such a credential, of the scheme Bearer: its events read without it are 401,
        /// with WWW-Authenticate: Bearer.
        /// </summary>
        [Test]
        public async Task A_session_without_the_one_time_password_is_forbidden_not_unauthorized()
        {

            await using var hub = await Hub.Start();

            using var ask     = new HttpRequestMessage(HttpMethod.Post, $"EVSEs/{E1}/evTaler/sessions") {
                                    Content = new StringContent($"{{\"exchange\":\"{EURExchangeKey}\",\"step\":{{\"quantity\":\"5\",\"unit\":\"kWh\"}}}}", Encoding.UTF8, "application/json")
                                };
            using var asked   = await hub.Client.SendAsync(ask);

            using var read    = await hub.Client.GetAsync("evTaler/sessions/unknown/events?after=0&timeout_ms=0");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(asked.StatusCode,                                          Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(asked.Headers.WwwAuthenticate,                             Is.Empty, "a challenge, of no scheme the password is sent in");
                Assert.That(read.StatusCode,                                           Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That(read.Headers.WwwAuthenticate.Select(challenge => challenge.Scheme), Is.EqualTo(new[] { "Bearer" }));
                Assert.That(hub.Control.Asked,                                         Is.Zero, "the charging station management system asked");
            }

        }

        #endregion

        #region Where_the_one_time_password_is_not_checked_the_operator_is_told()

        /// <summary>
        /// Where the web payments of an EVSE are not known, the driver gets 403, as with a wrong password, and the operator is
        /// told that no session is made there; where they can not be read, or are set wrongly, the driver is told only that the
        /// systems of the operator failed (502), and the operator what failed. Nothing is held either way.
        /// </summary>
        [Test]
        public async Task Where_the_one_time_password_is_not_checked_the_operator_is_told()
        {

            await using var hub = await Hub.Start();

            var totp = hub.Control.TOTPOf(E2)!;

            hub.Control.WebPayments.TryRemove(E2, out _);
            var (unknown, unknownJSON)  = await hub.Ask(E2, TOTP: totp);

            hub.Control.WebPayments[E2] = new EVTalerWebPayments("too-short", TimeSpan.FromSeconds(30));
            var (wrong, wrongJSON)      = await hub.Ask(E2, TOTP: totp);

            hub.Control.FailWebPayments = "The device model at 10.0.0.7:5432 refused.";
            var (failed, failedJSON)    = await hub.Ask(E2, TOTP: totp);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(unknown,                                          Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(unknownJSON["description"]?.Value<String>(),      Does.StartWith("The EVSE 'DE*GEF*E1*2' is asked for without the one-time password"));

                Assert.That(wrong,                                            Is.EqualTo(HttpStatusCode.BadGateway));
                Assert.That(wrongJSON["description"]?.Value<String>(),        Is.EqualTo(EVTalerOffersAPI.NotStarted));
                Assert.That(failed,                                           Is.EqualTo(HttpStatusCode.BadGateway));
                Assert.That(failedJSON["description"]?.Value<String>(),       Is.EqualTo(EVTalerOffersAPI.NotStarted));

                Assert.That(hub.Errors,                                       Has.Some.EqualTo("The EVSE 'DE*GEF*E1*2' gives no one-time password: no web payments of it are known, and no EV Taler session is made there!"));
                Assert.That(hub.Errors,                                       Has.Some.Contains("The one-time password of the EVSE 'DE*GEF*E1*2' was not checked: ").And.Contains("shared secret"));
                Assert.That(hub.Errors,                                       Has.Some.EqualTo("The one-time password of the EVSE 'DE*GEF*E1*2' was not checked: The device model at 10.0.0.7:5432 refused."));

                Assert.That(hub.Control.Asked,                                Is.Zero);
                Assert.That(hub.Offers.Sessions,                              Is.Empty);

            }

        }

        #endregion

        #region A_one_time_password_is_current_in_its_slot_and_the_ones_beside_it()

        /// <summary>
        /// The check of a one-time password keeps no state: it is current in its time slot and in the one before and after
        /// it, as the clocks of the station and of its charging station management system differ; not two slots away, not of
        /// another secret, not shorter. A validity time of 1 s is taken, and the shared secret is never written.
        /// </summary>
        [Test]
        public void A_one_time_password_is_current_in_its_slot_and_the_ones_beside_it()
        {

            var webPayments  = new EVTalerWebPayments("E1-shared-secret-of-the-test", TimeSpan.FromSeconds(3));
            var at           = DateTimeOffset.Parse("2026-11-12T12:00:01.500Z");

            String TOTPAt(EVTalerWebPayments WebPayments, Int32 Slots)
                => TOTPGenerator.GenerateTOTP(WebPayments.SharedSecret, WebPayments.ValidityTime, WebPayments.Length, TOTPTimestamp: at + Slots * WebPayments.ValidityTime).Current;

            var oneSecond    = webPayments with { ValidityTime = TimeSpan.FromSeconds(1) };

            using (Assert.EnterMultipleScope())
            {

                Assert.That(TOTPAt(webPayments,  0),                                                         Has.Length.EqualTo(12));
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments, -1), at),                               Is.True,  "the slot before");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments,  0), at),                               Is.True,  "its slot");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments,  1), at),                               Is.True,  "the slot after");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments, -2), at),                               Is.False, "two slots before");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments,  2), at),                               Is.False, "two slots after");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments,  0)[..11], at),                         Is.False, "shorter");
                Assert.That(webPayments.IsCurrent(TOTPAt(webPayments with { SharedSecret = "another-shared-secret-of-it" }, 0), at), Is.False, "another secret");

                Assert.That(oneSecond.IsCurrent(TOTPAt(oneSecond,  1), at),                                   Is.True,  "1 s");
                Assert.That(oneSecond.IsCurrent(TOTPAt(oneSecond, -2), at),                                   Is.False, "1 s, two slots before");

                Assert.That(webPayments.ToString(),                                                           Does.Not.Contain(webPayments.SharedSecret));
                Assert.That(() => new EVTalerWebPayments("too-short", TimeSpan.FromSeconds(30)).IsCurrent("abcdefghijkl", at),
                            Throws.ArgumentException);

            }

        }

        #endregion

        #region (class) PageEvents

        /// <summary>
        /// What a web payment page of a charging station management system does with what its backend tells, calling the
        /// backend in its own process, without an offers server: it checks every offer with an EVTalerOfferChecker before
        /// the driver sees it, and ends the session where one fails.
        /// </summary>
        private sealed class PageEvents(EVTalerOfferChecker Checker, IEVTalerBackend Backend) : IEVTalerSessionEvents
        {

            public String                        SessionId  => Checker.SessionId;
            public ConcurrentQueue<String>       Told       { get; } = new ();
            public ConcurrentQueue<EVTalerOffer> Offers     { get; } = new ();
            public TaskCompletionSource          Settled    { get; } = new (TaskCreationOptions.RunContinuationsAsynchronously);

            public async Task<EVTalerOfferResult> Offer(EVTalerOffer Offer)
            {

                Offers.Enqueue(Offer);

                if (Checker.TryAccept(Offer, out _, out var error))
                {
                    Told.Enqueue($"offer {Offer.Step}");
                    return new EVTalerOfferResult(true, null);
                }

                Told.Enqueue($"refused {Offer.Step}: {error}");
                Checker.End();
                await Backend.StopSession(SessionId, CancellationToken.None);
                return new EVTalerOfferResult(false, error);

            }

            public Task Paid(UInt32 Step, String OrderId)
            {
                Told.Enqueue($"paid {Step}");
                return Task.CompletedTask;
            }

            public Task Unpaid(UInt32 Step, String OrderId)
            {
                Told.Enqueue($"unpaid {Step}");
                return Task.CompletedTask;
            }

            public Task MeterValue(EVTalerSignedMeterValue Value, String At)
            {
                Checker.MeterValue(Value, At);
                Told.Enqueue($"meterValue {At}");
                return Task.CompletedTask;
            }

            public Task Stopped(String Reason, String? Description = null)
            {
                Checker.End();
                Told.Enqueue($"stopped {Reason}");
                return Task.CompletedTask;
            }

            public Task Settlement(EVTalerSettlement? Statement, IEnumerable<EVTalerRefund> Refunds)
            {
                Checker.End();
                Told.Enqueue(Statement is not null ? $"settlement {Statement.JSON["price"]}" : "settlement without statement");
                Settled.TrySetResult();
                return Task.CompletedTask;
            }

        }

        #endregion

        #region (static) AnchorAt(Hub, Identity = null, URLs)

        /// <summary>
        /// The trust anchor of the network at the given URLs, as an app pins it: the identity key of its operator, or the
        /// given one.
        /// </summary>
        private static RoamingNetworkTrustAnchor AnchorAt(Hub hub, POIPublicKey? Identity = null, params String[] URLs)

            => new (RN,
                    URLs.Length > 0
                        ? URLs.Select(url => URL.Parse(url))
                        : [ URL.Parse($"http://127.0.0.1:{hub.Server.TCPPort}/RNs/rn1") ],
                    [ (Identity ?? TestParties.Key(TestParties.Party(hub.History.Head.RoamingNetwork), POIKeyKind.Identity).Public).Id ]);

        #endregion

        #region (static) PageRequest(Cap = null)

        private static EVTalerSessionRequest PageRequest(Decimal? Cap = null)
        {

            Assert.That(EVTalerSessionRequest.TryParse(new JObject(new JProperty("exchange", EURExchangeKey),
                                                                   new JProperty("step",     new JObject(new JProperty("quantity", "5"),
                                                                                                         new JProperty("unit",     "kWh")))),
                                                       RN,
                                                       E1,
                                                       out var request,
                                                       out var requestError),
                        Is.True, requestError);

            return request! with { Cap = Cap };

        }

        #endregion


        #region A_backend_called_in_process_has_its_offers_checked_by_the_offer_checker()

        /// <summary>
        /// A web payment page of a charging station management system holds no history: it asks the hub for the EVSE as an
        /// app does (ChargingStationProofClient), against the trust anchor it pinned, with its current price statements,
        /// and calls its backend itself, checking every offer with an EVTalerOfferChecker as the offers server does. The
        /// session is paid in two steps of 5 kWh, charged and settled at 7.5 kWh.
        /// </summary>
        [Test]
        public async Task A_backend_called_in_process_has_its_offers_checked_by_the_offer_checker()
        {

            await using var hub = await Hub.Start();

            // DE*GEF states the prices of its ad hoc tariff at DE*GEF*E1*1, as the tariff gives them.
            var statement = Proofs.PriceStatementTests.Signer(GEF).StatePrices(RN,
                                                                               nameof(EVSE),
                                                                               E1.ToString(),
                                                                               new ChargingPrices([ new ChargingTariffPrices(AdHoc,
                                                                                                                             [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.FLAT,   0.50m),
                                                                                                                                                           new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, 0.65m, StepSize: 1) ]) ]) ]),
                                                                               0,
                                                                               null,
                                                                               DateTimeOffset.UtcNow.AddMinutes(-1));

            Assert.That(hub.History.TryAddPriceStatement(statement, out var statementError),  Is.EqualTo(POIPriceStatementResult.Taken), statementError);

            using var client = new ChargingStationProofClient();

            var proven = await client.GetEVSE(AnchorAt(hub), E1);

            Assert.That(proven.IsProven, Is.True, proven.ErrorResponse);

            var evse = proven.EVSE!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(evse.Station.ChargingStation["@id"]?.Value<String>(),                     Is.EqualTo(S1.ToString()));
                Assert.That(evse.PriceStatements.Select(priceStatement => priceStatement.Digest),     Is.EqualTo(new[] { statement.Digest }));
                Assert.That(evse.TrustAnchor.Keys,                                                    Is.EqualTo(new[] { TestParties.Key(TestParties.Party(hub.History.Head.RoamingNetwork), POIKeyKind.Identity).Public.Id }));
                Assert.That(evse.URL.ToString(),                                                      Is.EqualTo($"http://127.0.0.1:{hub.Server.TCPPort}/RNs/rn1"));
            }

            var sessionId  = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
            var request    = PageRequest();
            var checker    = new EVTalerOfferChecker(sessionId, request, evse.Station, evse.PriceStatements, VerifyMeterValue);
            var events     = new PageEvents(checker, hub.Backend);

            var started    = await hub.Backend.StartSession(new EVTalerSessionContext(sessionId, request, evse.Station, evse.PriceStatements, evse.At, events),
                                                            CancellationToken.None);

            Assert.That(started.Started, Is.True, started.Description);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(checker.LastStep?.Step.Step,  Is.EqualTo(1));
                Assert.That(checker.OfferedTotal,         Is.EqualTo(3.75m));
            }

            hub.Merchant.Pay(checker.LastStep!.Terms.OrderId);
            await WaitFor(() => hub.Control.Events.ContainsKey(sessionId));

            var t0          = DateTimeOffset.UtcNow.AddMinutes(-30);
            var startValue  = MeterValue(1000m, t0);

            await hub.Control.Events[sessionId].Started  (sessionId, startValue);
            await hub.Control.Events[sessionId].Delivered(sessionId, 4m);

            await WaitFor(() => checker.LastStep?.Step.Step == 2);

            hub.Merchant.Pay(checker.LastStep!.Terms.OrderId);
            await WaitFor(() => events.Told.Contains("paid 2"));

            hub.Control.EndValue = MeterValue(1007.5m, t0.AddMinutes(25));
            await hub.Backend.StopSession(sessionId, CancellationToken.None);

            await events.Settled.Task.WaitAsync(TimeSpan.FromSeconds(15));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(events.Told,           Is.EqualTo(new[] { "offer 1", "paid 1", "meterValue start", "offer 2", "paid 2", "meterValue end", "stopped driver", "settlement 5.38" }));
                Assert.That(checker.OfferedTotal,  Is.EqualTo(7.00m));
                Assert.That(checker.StartValue,    Is.EqualTo(startValue));
                Assert.That(checker.Ended,         Is.True);
                Assert.That(hub.Control.Calls,     Is.EqualTo(new[] { "start DE*GEF*E1*1 5 kWh", "limit 10 kWh", "stop" }));
                Assert.That(hub.Errors,            Is.Empty);
            }

        }

        #endregion

        #region The_offer_checker_refuses_what_the_offers_server_refuses()

        /// <summary>
        /// The checks of the offers server, for whoever relays the offers of a backend: an offer of step 1 is taken once, and
        /// refused again as the step after it is due; refused for another session, beyond the cap of the driver, after the
        /// session ended, and with an amount below the price of the step; a refused offer is not taken, so the next one must still be step 1.
        /// </summary>
        [Test]
        public async Task The_offer_checker_refuses_what_the_offers_server_refuses()
        {

            await using var hub = await Hub.Start();

            var station     = hub.Station();
            var statements  = hub.History.PriceStatementsOf(E1);
            var sessionId   = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
            var request     = PageRequest();
            var checker     = new EVTalerOfferChecker(sessionId, request, station, statements, VerifyMeterValue);
            var events      = new PageEvents(checker, hub.Backend);

            var started     = await hub.Backend.StartSession(new EVTalerSessionContext(sessionId, request, station, statements, DateTimeOffset.UtcNow, events),
                                                             CancellationToken.None);

            Assert.That(started.Started, Is.True, started.Description);
            Assert.That(events.Offers.TryPeek(out var offer1), Is.True);

            var tamperedTerms = (JObject) offer1!.ContractTerms.DeepClone();
            tamperedTerms["amount"] = "EUR:1.00";

            EVTalerOfferChecker New(String? SessionId = null, Decimal? Cap = null)
                => new (SessionId ?? sessionId, PageRequest(Cap), station, statements, VerifyMeterValue);

            var again     = New();
            var other     = New(SessionId: "another-session");
            var capped    = New(Cap: 3.00m);
            var ended     = New();
            var tampered  = New();

            ended.End();

            using (Assert.EnterMultipleScope())
            {

                Assert.That(again.TryAccept(offer1, out var verified, out var error),  Is.True, error);
                Assert.That(verified!.Step.Step,                                       Is.EqualTo(1));
                Assert.That(again.TryAccept(offer1, out _, out error),                 Is.False);
                Assert.That(error,                                                     Is.EqualTo("Step 1 is offered, not step 2, the one after the last!"));
                Assert.That(again.OfferedTotal,                                        Is.EqualTo(3.75m));

                Assert.That(other.TryAccept(offer1, out _, out error),                 Is.False);
                Assert.That(error,                                                     Is.EqualTo($"The contract terms are of the session '{sessionId}', not of this one!"));

                Assert.That(capped.TryAccept(offer1, out _, out error),                Is.False);
                Assert.That(error,                                                     Is.EqualTo("The offers of the session would cost 3.75 EUR, more than the cap of 3.00 EUR!"));

                Assert.That(ended.TryAccept(offer1, out _, out error),                 Is.False);
                Assert.That(error,                                                     Is.EqualTo("The session has ended: no step is offered after it!"));

                Assert.That(tampered.TryAccept(offer1 with { ContractTerms = tamperedTerms }, out _, out error),  Is.False);
                Assert.That(error,                                                     Does.StartWith("The amount 1.00 EUR of step 1 is not what it covers"));
                Assert.That(tampered.LastStep,                                         Is.Null);
                Assert.That(tampered.OfferedTotal,                                     Is.Zero);
                Assert.That(tampered.TryAccept(offer1, out _, out error),              Is.True, error);

            }

            await hub.Backend.StopSession(sessionId, CancellationToken.None);

        }

        #endregion

        #region The_proof_client_tries_the_next_URL_and_refuses_what_it_does_not_prove()

        /// <summary>
        /// The client takes the next URL of the trust anchor where one does not answer; it proves nothing against the identity
        /// key of another operator, of an EVSE the server does not know, or with an answer larger than it reads.
        /// </summary>
        [Test]
        public async Task The_proof_client_tries_the_next_URL_and_refuses_what_it_does_not_prove()
        {

            await using var hub = await Hub.Start();

            var live      = $"http://127.0.0.1:{hub.Server.TCPPort}/RNs/rn1";
            var listener  = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var dead      = $"http://127.0.0.1:{((IPEndPoint) listener.LocalEndpoint).Port}/RNs/rn1";
            listener.Stop();

            var stranger  = TestParties.Key(TestParties.Party(RoamingNetwork_Id.Parse("rn-stranger")), POIKeyKind.Identity).Public;

            using var client  = new ChargingStationProofClient(RequestTimeout: TimeSpan.FromSeconds(5));
            using var small   = new ChargingStationProofClient(MaxResponseSize: 100);

            var next          = await client.GetEVSE(AnchorAt(hub, null, dead, live), E1);
            var notTrusted    = await client.GetEVSE(AnchorAt(hub, stranger),          E1);
            var unknown       = await client.GetEVSE(AnchorAt(hub),                    EVSE_Id.Parse("DE*GEF*E9*9"));
            var tooLarge      = await small. GetEVSE(AnchorAt(hub),                    E1);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(next.IsProven,                Is.True, next.ErrorResponse);
                Assert.That(next.EVSE?.URL.ToString(),    Is.EqualTo(live));

                Assert.That(notTrusted.IsProven,          Is.False);
                Assert.That(notTrusted.ErrorResponse,     Does.StartWith($"The EVSE '{E1}' is proven at no URL of the roaming network 'rn1': {live}: The proof of the charging station is not verified: "));

                Assert.That(unknown.IsProven,             Is.False);
                Assert.That(unknown.ErrorResponse,        Does.Contain("The proof of the charging station is not read: The server answered 404."));

                Assert.That(tooLarge.IsProven,            Is.False);
                Assert.That(tooLarge.ErrorResponse,       Does.Contain("The proof of the charging station is not read: The answer is larger than 100 bytes."));

            }

        }

        #endregion

        #region (class) ServerViews

        /// <summary>
        /// POI servers as the test plays them, by the host of their URL: each gives the proof and the price statements it is
        /// told to, once the test lets it, and one it knows nothing of never answers.
        /// </summary>
        private sealed class ServerViews : HttpMessageHandler
        {

            public Dictionary<String, (RoamingNetworkProof Proof, RoamingNetworkPriceStatement[] PriceStatements)>  Views   { get; } = [];
            public ConcurrentQueue<String>                                                                          Asked   { get; } = new ();
            public Dictionary<String, Task>                                                                         Waits   { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage Request, CancellationToken CancellationToken)
            {

                Asked.Enqueue(Request.RequestUri!.Host);

                if (!Views.TryGetValue(Request.RequestUri.Host, out var view))
                    await Task.Delay(Timeout.InfiniteTimeSpan, CancellationToken);

                if (Waits.TryGetValue(Request.RequestUri.Host, out var wait))
                    await wait.WaitAsync(CancellationToken);

                var path = Request.RequestUri.AbsolutePath;
                var json = path.EndsWith("/proof",         StringComparison.Ordinal) ? view.Proof.ToJSON()
                         : path.EndsWith("/keyStatements", StringComparison.Ordinal) ? new JObject(new JProperty("keyStatements",   new JArray()))
                         :                                                             new JObject(new JProperty("priceStatements", new JArray(view.PriceStatements.Select(statement => statement.ToJSON()))));

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json") };

            }

        }

        #endregion

        #region (static) Stated(Price, Sequence, Previous, At, ValidFrom = null, ValidUntil = null)

        /// <summary>
        /// A price statement of DE*GEF for DE*GEF*E1*1: its ad hoc tariff at the given price per kWh.
        /// </summary>
        private static RoamingNetworkPriceStatement Stated(Decimal                      Price,
                                                           UInt64                       Sequence,
                                                           String?                      Previous,
                                                           DateTimeOffset               At,
                                                           DateTimeOffset?              ValidFrom    = null,
                                                           DateTimeOffset?              ValidUntil   = null)

            => Proofs.PriceStatementTests.Signer(GEF).StatePrices(RN,
                                                                  nameof(EVSE),
                                                                  E1.ToString(),
                                                                  new ChargingPrices([ new ChargingTariffPrices(AdHoc,
                                                                                                                [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, Price, StepSize: 1) ]) ]) ]),
                                                                  Sequence,
                                                                  Previous,
                                                                  At,
                                                                  ValidFrom ?? At,
                                                                  ValidUntil);

        #endregion

        #region (static) ProofOf(History, At)

        private static RoamingNetworkProof ProofOf(RoamingNetworkHistory History, DateTimeOffset At)
        {
            Assert.That(History.TryGetChargingStationProof(E1, out var proof, out var error, null, At), Is.True, error);
            return proof!;
        }

        #endregion

        #region (static) AnchorOf(History, Hosts)

        private static RoamingNetworkTrustAnchor AnchorOf(RoamingNetworkHistory History, params String[] Hosts)

            => new (RN,
                    Hosts.Select(host => URL.Parse($"http://{host}/RNs/rn1")),
                    [ TestParties.Key(TestParties.Party(History.Head.RoamingNetwork), POIKeyKind.Identity).Public.Id ]);

        #endregion

        #region The_proof_client_passes_over_a_server_giving_an_older_price_than_seen()

        /// <summary>
        /// A price statement without validUntil is valid until the next one: a server that did not get the next one, or keeps
        /// it back, gives the old one validly signed. A client remembering what it saw takes the next URL then, and proves
        /// nothing where there is none; one that does not remember takes it.
        /// </summary>
        [Test]
        public async Task The_proof_client_passes_over_a_server_giving_an_older_price_than_seen()
        {

            var now       = DateTimeOffset.UtcNow;
            var history   = NewHistory(now);
            var proof     = ProofOf(history, now);
            var old       = Stated(0.65m, 0, null,       now.AddMinutes(-10));
            var current   = Stated(0.79m, 1, old.Digest, now.AddMinutes(-5));
            var views     = new ServerViews();
            var lastSeen  = new LastSeenVersions();

            using var client = new ChargingStationProofClient(views);

            Task<ChargingStationProofResult> Get(LastSeenVersions? LastSeen, params String[] Hosts)
                => client.GetEVSE(AnchorOf(history, Hosts), E1, now, LastSeen: LastSeen);

            views.Views["new"]   = (proof, [ current ]);
            views.Views["old"]   = (proof, [ old ]);
            views.Views["none"]  = (proof, []);

            var first         = await Get(lastSeen, "new");
            var again         = await Get(lastSeen, "new");
            var passedOver    = await Get(lastSeen, "old", "none", "new");
            var refused       = await Get(lastSeen, "old");
            var missing       = await Get(lastSeen, "none");
            var unremembered  = await Get(null,     "old");
            var firstSeen     = await Get(new LastSeenVersions(), "old", "new");

            using (Assert.EnterMultipleScope())
            {

                Assert.That(first.IsProven,                Is.True, first.ErrorResponse);
                Assert.That(again.IsProven,                Is.True, again.ErrorResponse);

                Assert.That(passedOver.EVSE?.URL.ToString(),                       Is.EqualTo("http://new/RNs/rn1"), passedOver.ErrorResponse);
                Assert.That(passedOver.EVSE?.PriceStatements.Single().Digest,      Is.EqualTo(current.Digest));

                Assert.That(passedOver.OutdatedAnswers.Select(answer => answer.URL.ToString()),  Is.EqualTo(new[] { "http://old/RNs/rn1", "http://none/RNs/rn1" }), "Told, although the EVSE is proven.");
                Assert.That(again.OutdatedAnswers,         Is.Empty);

                Assert.That(refused.IsProven,              Is.False);
                Assert.That(refused.OutdatedAnswers.Single().Description,  Is.EqualTo("The price statement 0 of the EVSE 'DE*GEF*E1*1' is an older one: its price statement 1 was seen!"));
                Assert.That(refused.ErrorResponse,         Does.EndWith("http://old/RNs/rn1: The price statement 0 of the EVSE 'DE*GEF*E1*1' is an older one: its price statement 1 was seen!"));

                Assert.That(missing.IsProven,              Is.False);
                Assert.That(missing.ErrorResponse,         Does.EndWith("http://none/RNs/rn1: The price statement of the EVSE 'DE*GEF*E1*1' is missing, although its price statement 1 was seen and is still valid!"));

                Assert.That(unremembered.IsProven,         Is.True, unremembered.ErrorResponse);
                Assert.That(firstSeen.EVSE?.URL.ToString(), Is.EqualTo("http://old/RNs/rn1"), "What was never seen is not missed.");

            }

        }

        #endregion

        #region The_last_seen_price_statement_is_not_contradicted_and_only_a_signed_one_is_remembered()

        /// <summary>
        /// Another statement of the sequence seen last, one after it naming another before it, and one too far beyond it are
        /// refused, and none of them is remembered; nor is one its operator did not sign, which would else have every later
        /// one refused. One seen before it is in force replaces nothing yet, and one that is over is not missed.
        /// </summary>
        [Test]
        public async Task The_last_seen_price_statement_is_not_contradicted_and_only_a_signed_one_is_remembered()
        {

            var now       = DateTimeOffset.UtcNow;
            var history   = NewHistory(now);
            var proof     = ProofOf(history, now);
            var zero      = Stated(0.65m, 0, null,         now.AddMinutes(-10));
            var one       = Stated(0.79m, 1, zero.Digest,  now.AddMinutes(-5));
            var views     = new ServerViews();
            var lastSeen  = new LastSeenVersions();

            using var client = new ChargingStationProofClient(views);

            async Task<String?> Refusal(RoamingNetworkPriceStatement? Statement, DateTimeOffset? At = null)
            {
                views.Views["poi"] = (proof, Statement is null ? [] : [ Statement ]);
                return (await client.GetEVSE(AnchorOf(history, "poi"), E1, At ?? now, LastSeen: lastSeen)).ErrorResponse;
            }

            var forged = one.ToJSON();
            forged["sequence"] = 900_000;

            Assert.That(RoamingNetworkPriceStatement.TryParse(forged, out var forgedStatement, out var forgedError), Is.True, forgedError);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(await Refusal(one),                                                                 Is.Null);
                Assert.That(await Refusal(forgedStatement),                                                     Does.Contain("The price statements are not verified: The signature of the price statement is invalid"));
                Assert.That(await Refusal(Stated(0.10m, 1,         zero.Digest, now.AddMinutes(-5))),           Does.EndWith("The price statement 1 of the EVSE 'DE*GEF*E1*1' is another one than the one seen: a split view!"));
                Assert.That(await Refusal(Stated(0.10m, 2,         zero.Digest, now.AddMinutes(-4))),           Does.EndWith("The price statement 2 of the EVSE 'DE*GEF*E1*1' does not follow the one seen before!"));
                Assert.That(await Refusal(Stated(0.10m, 1_000_002, one.Digest,  now.AddMinutes(-4))),           Does.EndWith("The price statement 1000002 of the EVSE 'DE*GEF*E1*1' lies more than 1000000 beyond the one seen before, 1!"));
                Assert.That(await Refusal(one),                                                                 Is.Null, "Nothing refused was remembered.");

                // Statement 2 begins in five minutes and ends in ten.
                var two = Stated(0.99m, 2, one.Digest, now, ValidFrom: now.AddMinutes(5), ValidUntil: now.AddMinutes(10));

                Assert.That(await Refusal(two),                          Is.Null);
                Assert.That(await Refusal(one),                          Is.Null,                              "Not in force yet, it replaces nothing.");
                Assert.That(await Refusal(one,  now.AddMinutes( 6)),     Does.EndWith("its price statement 2 was seen!"));
                Assert.That(await Refusal(null, now.AddMinutes( 6)),     Does.Contain("is missing, although its price statement 2 was seen"));
                Assert.That(await Refusal(one,  now.AddMinutes(11)),     Does.EndWith("its price statement 2 was seen!"), "Over, it still replaced the one before.");
                Assert.That(await Refusal(null, now.AddMinutes(11)),     Is.Null,                              "Over, it is not missed.");

            }

        }

        #endregion

        #region The_proof_client_passes_over_an_older_version_unless_it_is_attested_later()

        /// <summary>
        /// A version of a lower revision than seen is refused while its attestations are no later ones. Attested later, it is
        /// what the operator says to be its version now, as the first ones of a next epoch, whose revisions begin at 0 again.
        /// </summary>
        [Test]
        public async Task The_proof_client_passes_over_an_older_version_unless_it_is_attested_later()
        {

            var now       = DateTimeOffset.UtcNow;
            var at        = now.AddMinutes(3);
            var history   = NewHistory(now);
            var before    = ProofOf(history, now);

            Assert.That(history.TryAttest(out _, out var attestError, now.AddMinutes(2)),  Is.True, attestError);

            var renewed   = ProofOf(history, at);
            var network   = history.Head.RoamingNetwork;
            var result    = history.Commit(network.CreateSignedChangeSet([ RoamingNetworkChange.UpdateProperty(network, "dataSource", null, "v1") ]));

            Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            Assert.That(history.TryAttest(out _, out attestError, now.AddMinutes(1)),      Is.True, attestError);

            var after     = ProofOf(history, now.AddMinutes(1));
            var views     = new ServerViews();
            var lastSeen  = new LastSeenVersions();

            using var client = new ChargingStationProofClient(views);

            async Task<ChargingStationProofResult> Get(RoamingNetworkProof Proof)
            {
                views.Views["poi"] = (Proof, []);
                return await client.GetEVSE(AnchorOf(history, "poi"), E1, at, LastSeen: lastSeen);
            }

            var newest    = await Get(after);
            var older     = await Get(before);
            var later     = await Get(renewed);
            var newer     = await Get(after);
            var olderYet  = await Get(before);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(newest.  IsProven,       Is.True,  newest.ErrorResponse);
                Assert.That(older.   IsProven,       Is.False);
                Assert.That(older.   ErrorResponse,  Does.Contain($"The version of the roaming network 'rn1' is an older one: revision {before.Revision}, attested at "));
                Assert.That(later.   IsProven,       Is.True,  later.ErrorResponse);
                Assert.That(newer.   IsProven,       Is.True,  newer.ErrorResponse);
                Assert.That(olderYet.IsProven,       Is.False);
            }

        }

        #endregion

        #region What_was_seen_last_survives_a_restart_and_can_be_forgotten()

        /// <summary>
        /// Written as a text and read again, what was seen last still refuses the older price statement and takes the one it
        /// saw; forgotten, the older one is taken as the first one. What is no such text is refused.
        /// </summary>
        [Test]
        public async Task What_was_seen_last_survives_a_restart_and_can_be_forgotten()
        {

            var now       = DateTimeOffset.UtcNow;
            var history   = NewHistory(now);
            var proof     = ProofOf(history, now);
            var old       = Stated(0.65m, 0, null,       now.AddMinutes(-10));
            var current   = Stated(0.70m, 1, old.Digest, now.AddMinutes(-5));
            var views     = new ServerViews();
            var lastSeen  = new LastSeenVersions();

            views.Views["new"]  = (proof, [ current ]);
            views.Views["old"]  = (proof, [ old ]);

            using var client = new ChargingStationProofClient(views);

            Assert.That((await client.GetEVSE(AnchorOf(history, "new"), E1, now, LastSeen: lastSeen)).IsProven,  Is.True);

            var text = lastSeen.ToJSON().ToString();

            Assert.That(LastSeenVersions.TryParse(text, out var restarted, out var error),  Is.True, error);

            var older      = await client.GetEVSE(AnchorOf(history, "old"), E1, now, LastSeen: restarted);
            var same       = await client.GetEVSE(AnchorOf(history, "new"), E1, now, LastSeen: restarted);
            var written    = restarted!.ToJSON().ToString();
            var forgotten  = restarted.Forget(RN);
            var first      = await client.GetEVSE(AnchorOf(history, "old"), E1, now, LastSeen: restarted);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(older.OutdatedAnswers,                Has.Count.EqualTo(1), older.ErrorResponse);
                Assert.That(same.IsProven,                        Is.True, same.ErrorResponse);
                Assert.That(written,                              Is.EqualTo(text));
                Assert.That(forgotten,                            Is.True);
                Assert.That(first.IsProven,                       Is.True, first.ErrorResponse);
                Assert.That(new LastSeenVersions().Forget(RN),    Is.False);

                Assert.That(LastSeenVersions.TryParse("{",                                              out _, out error),  Is.False);
                Assert.That(error,                                Does.StartWith("The latest versions seen are no JSON: "));
                Assert.That(LastSeenVersions.TryParse("{}",                                             out _, out error),  Is.False);
                Assert.That(error,                                Is.EqualTo("The latest versions seen are a JSON object with an array 'roamingNetworks'!"));
                Assert.That(LastSeenVersions.TryParse(text.Replace("\"revision\": ", "\"revision\": -"),  out _, out error),  Is.False);
                Assert.That(error,                                Is.EqualTo("The latest versions seen name an invalid roaming network!"));
                Assert.That(LastSeenVersions.TryParse(text.Replace("\"sequence\": 1", "\"sequence\": \"1\""),  out _, out error),  Is.False);
                Assert.That(error,                                Does.StartWith("The latest versions seen of the roaming network 'rn1' have an invalid price statement: "));

            }

        }

        #endregion

        #region A_server_is_not_behind_that_was_asked_before_the_new_price_was_seen()

        /// <summary>
        /// Two calls at the same time: the slower one was asked before the other one saw the new price statement, and is no
        /// older than what had been seen then. It does not take back what the other one saw.
        /// </summary>
        [Test]
        public async Task A_server_is_not_behind_that_was_asked_before_the_new_price_was_seen()
        {

            var now       = DateTimeOffset.UtcNow;
            var history   = NewHistory(now);
            var proof     = ProofOf(history, now);
            var old       = Stated(0.65m, 0, null,       now.AddMinutes(-10));
            var current   = Stated(0.79m, 1, old.Digest, now.AddMinutes(-5));
            var views     = new ServerViews();
            var lastSeen  = new LastSeenVersions();
            var answers   = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            views.Views["fast"]  = (proof, [ current ]);
            views.Views["slow"]  = (proof, [ old ]);
            views.Waits["slow"]  = answers.Task;

            using var client = new ChargingStationProofClient(views);

            var slow    = client.GetEVSE(AnchorOf(history, "slow"), E1, now, LastSeen: lastSeen);
            await WaitFor(() => views.Asked.Contains("slow"));

            var fast    = await client.GetEVSE(AnchorOf(history, "fast"), E1, now, LastSeen: lastSeen);
            answers.SetResult();

            var behind  = await slow;
            var after   = await client.GetEVSE(AnchorOf(history, "slow"), E1, now, LastSeen: lastSeen);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(fast.  IsProven,         Is.True,  fast.ErrorResponse);
                Assert.That(behind.IsProven,         Is.True,  behind.ErrorResponse);
                Assert.That(behind.OutdatedAnswers,  Is.Empty);
                Assert.That(after. IsProven,         Is.False, "Asked now, it is behind.");
            }

        }

        #endregion

        #region The_proof_client_asks_all_URLs_no_longer_than_its_total_timeout()

        /// <summary>
        /// A server that never answers takes its share of the total timeout, and leaves the next one its own; a call
        /// cancelled by its caller is cancelled, not refused.
        /// </summary>
        [Test]
        public async Task The_proof_client_asks_all_URLs_no_longer_than_its_total_timeout()
        {

            var now      = DateTimeOffset.UtcNow;
            var history  = NewHistory(now);
            var views    = new ServerViews();

            views.Views["live"] = (ProofOf(history, now), []);

            using var client     = new ChargingStationProofClient(views, RequestTimeout: TimeSpan.FromMinutes(5), TotalTimeout: TimeSpan.FromSeconds(0.5));
            using var longer     = new ChargingStationProofClient(views, RequestTimeout: TimeSpan.FromMinutes(5), TotalTimeout: TimeSpan.FromSeconds(10));
            using var patient    = new ChargingStationProofClient(views, RequestTimeout: TimeSpan.FromMinutes(5), TotalTimeout: TimeSpan.FromMinutes(5));
            using var cancelled  = new CancellationTokenSource(TimeSpan.FromSeconds(0.5));

            var result  = await client.GetEVSE(AnchorOf(history, "silent", "next"), E1, now).WaitAsync(TimeSpan.FromSeconds(30));
            var asked   = views.Asked.ToArray();
            var next    = await longer.GetEVSE(AnchorOf(history, "silent", "live"), E1, now).WaitAsync(TimeSpan.FromSeconds(30));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.IsProven,       Is.False);
                Assert.That(result.ErrorResponse,  Does.EndWith("http://silent/RNs/rn1: The server did not answer in its share of the time all URLs are asked for. | http://next/RNs/rn1: The server did not answer in its share of the time all URLs are asked for."));
                Assert.That(asked,                 Is.EqualTo(new[] { "silent", "next" }));
                Assert.That(next.EVSE?.URL.ToString(),  Is.EqualTo("http://live/RNs/rn1"), next.ErrorResponse);
                Assert.That(async () => await patient.GetEVSE(AnchorOf(history, "silent"), E1, CancellationToken: cancelled.Token).WaitAsync(TimeSpan.FromSeconds(30)),
                            Throws.InstanceOf<OperationCanceledException>());
                Assert.That(() => new ChargingStationProofClient(TotalTimeout: TimeSpan.Zero),  Throws.TypeOf<ArgumentOutOfRangeException>());
            }

        }

        #endregion

        #region (static) WaitFor(Condition)

        private static async Task WaitFor(Func<Boolean> Condition)
        {

            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);

            while (!Condition())
            {
                if (DateTimeOffset.UtcNow > deadline)
                    Assert.Fail("A condition did not come true in time.");
                await Task.Delay(20);
            }

        }

        #endregion

        #region (static) Base64Of(Base64URL)

        private static String Base64Of(String Base64URL)
        {
            var text = Base64URL.Replace('-', '+').Replace('_', '/');
            return text + new String('=', (4 - text.Length % 4) % 4);
        }

        #endregion

    }

}

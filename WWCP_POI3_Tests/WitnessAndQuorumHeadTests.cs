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

using System.Net;
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI.tests.Proofs;
using cloud.charging.open.protocols.WWCP.POI.tests.WebSockets;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Sync
{

    /// <summary>
    /// End-to-end tests for AP 2.2 (automated checkpoint scheduler, multi-hub RNO checkpoint co-signing, dedicated
    /// read-only checkpoint witness service, pre-session <see cref="PricePublicationReceipt"/> issuance) and AP 2.3
    /// (bidirectional cross-hub root attestation gossip, quorum-anchored head selection, and compaction pruning of
    /// abandoned unquorumed conflicting side branches).
    /// </summary>
    [TestFixture]
    public class WitnessAndQuorumHeadTests
    {

        #region Data & Helpers

        private static readonly DateTimeOffset T0 = Timestamp.Now.AddMinutes(-10);

        private static readonly Ed25519PrivateKeyParameters Witness1CheckpointKey = new (Convert.FromHexString("1112131415161718191a1b1c1d1e1f202122232425262728292a2b2c2d2e2f30"), 0);
        private static readonly Ed25519PrivateKeyParameters Witness1ReceiptKey    = new (Convert.FromHexString("3132333435363738393a3b3c3d3e3f404142434445464748494a4b4c4d4e4f50"), 0);
        private static readonly Ed25519PrivateKeyParameters Witness2ReceiptKey    = new (Convert.FromHexString("5152535455565758595a5b5c5d5e5f606162636465666768696a6b6c6d6e6f70"), 0);
        private static readonly Ed25519PrivateKeyParameters GefSigningKey         = new (Convert.FromHexString("7172737475767778797a7b7c7d7e7f808182838485868788898a8b8c8d8e8f90"), 0);

        private sealed class ShareholderHub : IAsyncDisposable
        {

            public String                                 Holder      { get; }
            public HTTPServer                             HTTPServer  { get; }
            public POI_API                                API         { get; }
            public RoamingNetworkHistory                  History     { get; }
            public RoamingNetworkCheckpointScheduler?     Scheduler   { get; set; }
            public List<RoamingNetworkPeer>               Peers       { get; } = [];

            public Uri BaseURI
                => new ($"http://127.0.0.1:{HTTPServer.TCPPort}");

            public Uri WebSocketURI
                => new ($"ws://127.0.0.1:{HTTPServer.TCPPort}/RNs/{History.RoamingNetworkId}/history/ws");

            public ShareholderHub(String                             Holder,
                                  RoamingNetworkHistory              History,
                                  VerifyCheckpointSignatureDelegate? VerifyCheckpointSignature = null)
            {

                this.Holder      = Holder;
                this.History     = History;
                this.HTTPServer  = new HTTPServer(
                                       IPAddress:  IPv4Address.Localhost,
                                       TCPPort:    IPPort.Zero,
                                       AutoStart:  true
                                   );

                this.API         = new POI_API(HTTPServer) {
                                       AuthorizeChangeSetSubmission  = (_, _) => true,
                                       AuthorizeCommitPush           = (_, _) => true,
                                       AuthorizeCheckpointPush       = (_, _) => true,
                                       AuthorizeCheckpointSignature  = (_, _, _) => true,
                                       AuthorizeStatusPush           = (_, _, _) => true,
                                       VerifyAttestation             = History.VerifyCertifiedOperatorAttestation,
                                       VerifyCheckpointSignature     = VerifyCheckpointSignature ?? History.VerifyCertifiedOperatorCheckpointSignature
                                   };

                this.API.AddRoamingNetworkHistory(History);

            }

            public async Task<RoamingNetworkPeer> ConnectToAsync(ShareholderHub                      Other,
                                                                 RoamingNetworkTrustAnchor           TrustAnchor,
                                                                 VerifyCheckpointSignatureDelegate?  VerifyCheckpointSignature = null)
            {

                var peer = new RoamingNetworkPeer(
                               Other.WebSocketURI,
                               History,
                               new RoamingNetworkPeerOptions {
                                   TrustAnchor                = TrustAnchor,
                                   PushCommits                = true,
                                   PushAttestations           = true,
                                   FollowCheckpoints          = true,
                                   PushCheckpoints            = true,
                                   FollowPriceStatements      = true,
                                   PushPriceStatements        = true,
                                   VerifyAttestation          = History.VerifyCertifiedOperatorAttestation,
                                   VerifyCheckpointSignature  = VerifyCheckpointSignature ?? History.VerifyCertifiedOperatorCheckpointSignature,
                                   MinReconnectDelay          = TimeSpan.FromMilliseconds(40),
                                   MaxReconnectDelay          = TimeSpan.FromMilliseconds(150)
                               }
                           );

                Peers.Add(peer);

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await peer.StartAsync(timeout.Token);

                return peer;

            }

            public async ValueTask DisposeAsync()
            {
                if (Scheduler is not null)
                    await Scheduler.DisposeAsync();

                foreach (var peer in Peers)
                    await peer.DisposeAsync();
                Peers.Clear();

                await HTTPServer.DisposeAsync();
                await API.DisposeAsync();
            }

        }

        private sealed class WitnessNode : IAsyncDisposable
        {

            public HTTPServer                    HTTPServer  { get; }
            public POI_API                       API         { get; }
            public RoamingNetworkWitnessService  Service     { get; }

            public Uri BaseURI
                => new ($"http://127.0.0.1:{HTTPServer.TCPPort}");

            public WitnessNode(RoamingNetworkWitnessService Service)
            {

                this.Service     = Service;
                this.HTTPServer  = new HTTPServer(
                                       IPAddress:  IPv4Address.Localhost,
                                       TCPPort:    IPPort.Zero,
                                       AutoStart:  true
                                   );

                this.API         = new POI_API(HTTPServer) {
                                       WitnessService = Service
                                   };

            }

            public async ValueTask DisposeAsync()
            {
                await Service.DisposeAsync();
                await HTTPServer.DisposeAsync();
                await API.DisposeAsync();
            }

        }

        private static (ECPrivateKeyParameters Private, POIPublicKey Public) HolderKey(RoamingNetwork_Id  NetworkId,
                                                                                       String             Holder,
                                                                                       POIKeyKind         Kind)

            => TestParties.QuorumKey(NetworkId, Holder, Kind);

        private static RoamingNetworkCommitSigner HolderPartySigner(RoamingNetwork_Id  NetworkId,
                                                                    String             Holder)
        {
            var (priv, pub) = HolderKey(NetworkId, Holder, POIKeyKind.Signing);
            return new RoamingNetworkCommitSigner(priv, pub.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, Holder);
        }

        private static RoamingNetwork BuildQuorumNetworkWithGefKey(Byte             MinConsensus,
                                                                   DateTimeOffset   SignedAt,
                                                                   out POIPublicKey GefPublicSigningKey,
                                                                   params String[]  Holders)
        {

            var plain         = StationProofTests.NewNetwork();
            var json          = plain.ToJSON(IncludeETags: false);
            var operatorJSON  = (JObject) json[RoamingNetwork.PropertyKeys.Operator]!;
            var operatorId    = TestParties.OperatorId(plain.Id);

            var identityKeys  = Holders.Select (holder => HolderKey(plain.Id, holder, POIKeyKind.Identity).Public).
                                        OrderBy(key    => key.Id, StringComparer.Ordinal).
                                        ToArray();

            var certificates  = Holders.Select (holder => RoamingNetworkSigningKeyCertificate.Create(
                                                              HolderKey(plain.Id, holder, POIKeyKind.Identity).Private,
                                                              COSEAlgorithm.ES512,
                                                              operatorId,
                                                              HolderKey(plain.Id, holder, POIKeyKind.Signing).Public,
                                                              SignedAt)).
                                        OrderBy(cert   => cert.SigningKey.Id, StringComparer.Ordinal).
                                        ToArray();

            var statement     = RoamingNetworkKeyStatement.Create(
                                    Holders.Select(holder => ((AsymmetricKeyParameter) HolderKey(plain.Id, holder, POIKeyKind.Identity).Private, COSEAlgorithm.ES512)),
                                    MinConsensus,
                                    plain.Id,
                                    operatorId,
                                    identityKeys,
                                    SignedAt,
                                    SignedAt.AddDays(30)
                                );

            operatorJSON.Remove(POIPartyKeys.SigningKeysProperty);
            operatorJSON[POIPartyKeys.IdentityKeysProperty]                = new JArray(identityKeys.Select(key  => key. ToJSON(Embedded: true)));
            operatorJSON[RoamingNetworkSigningKeyCertificate.JSONProperty] = new JArray(certificates.Select(cert => cert.ToJSON(Embedded: true)));
            operatorJSON[RoamingNetworkKeyStatement.JSONProperty]          = statement.ToJSON(Embedded: true);

            if (MinConsensus > 1)
                operatorJSON[POIPartyKeys.MinConsensusProperty] = MinConsensus;
            else
                operatorJSON.Remove(POIPartyKeys.MinConsensusProperty);

            // Give DE*GEF an explicit signing key for price statements and party properties.
            GefPublicSigningKey = POIPublicKey.From(GefSigningKey, NotBefore: SignedAt.AddDays(-1), NotAfter: SignedAt.AddDays(30));
            var gefJSON = ((JArray) json["chargingStationOperators"]!).Cast<JObject>().First(o => o["@id"]?.Value<String>() == "DE*GEF");
            gefJSON[POIPartyKeys.SigningKeysProperty] = new JArray(GefPublicSigningKey.ToJSON(Embedded: true));

            return RoamingNetwork.Parse(json);

        }

        private static RoamingNetworkHistory StartSingleHolderHistory(RoamingNetwork                   Network,
                                                                      String                           LocalHolder,
                                                                      IRoamingNetworkHistoryStore?     Store     = null,
                                                                      RoamingNetworkHistoryRetention?  Retention = null,
                                                                      IRoamingNetworkHistoryArchive?   Archive   = null)
        {

            var history = RoamingNetworkHistory.Start(
                              RoamingNetwork.Parse(Network.ToJSON(IncludeETags: false)),
                              Store:      Store,
                              Retention:  Retention,
                              Archive:    Archive
                          );

            var signer = HolderPartySigner(Network.Id, LocalHolder);
            history.AttestationSigners = [ signer ];
            history.CheckpointSigners  = [ signer ];

            Assert.That(history.TryAttest(out _, out var error), Is.True, error);

            return history;

        }

        private static RoamingNetworkTrustAnchor AnchorOf(RoamingNetwork Network)

            => new (Network.Id,
                    [ URL.Parse($"https://hub.example/poi/RNs/{Network.Id}") ],
                    QuorumTests.HoldersOf(Network),
                    Network.Operator!.MinConsensus);

        private static RoamingNetworkChangeSet SignByHolders(RoamingNetworkChangeSet  ChangeSet,
                                                             RoamingNetwork_Id        NetworkId,
                                                             params String[]          Holders)
        {

            foreach (var holder in Holders)
            {
                var (priv, pub) = HolderKey(NetworkId, holder, POIKeyKind.Signing);
                ChangeSet = ChangeSet.Sign(priv, pub.Id, COSEAlgorithm.ES256);
            }

            return ChangeSet;

        }

        private static async Task<Boolean> Eventually(Func<Boolean> Condition,
                                                      Int32         Attempts = 200)
        {

            for (var i = 0; i < Attempts; i++)
            {
                if (Condition())
                    return true;

                await Task.Delay(25);
            }

            return Condition();

        }

        private static String SamplePriceStatusText(String TariffId = "DE*GEF*T2", Decimal EnergyPrice = 0.42m)
            => new ChargingPrices([
                   new ChargingTariffPrices(
                       ChargingTariff_Id.Parse(TariffId),
                       [ new ChargingTariffElement([ new ChargingPriceComponent(ChargingDimensionTypes.ENERGY, EnergyPrice, StepSize: 1) ]) ]
                   )
               ]).Text;

        #endregion


        #region Three_hubs_gossip_attestations_and_serve_quorum_verified_station_and_offer_proofs()

        [Test]
        public async Task Three_hubs_gossip_attestations_and_serve_quorum_verified_station_and_offer_proofs()
        {

            var network = BuildQuorumNetworkWithGefKey(2, T0, out _, "Alpha", "Beta", "Gamma");
            var anchor  = AnchorOf(network);

            // Each hub holds ONLY its own single shareholder signing key!
            await using var hubA = new ShareholderHub("Alpha", StartSingleHolderHistory(network, "Alpha"));
            await using var hubB = new ShareholderHub("Beta",  StartSingleHolderHistory(network, "Beta"));
            await using var hubC = new ShareholderHub("Gamma", StartSingleHolderHistory(network, "Gamma"));

            // Before connecting, each hub only holds 1 attestation (< minConsensus 2), so its proof fails verification.
            Assert.That(hubA.History.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var soloProof, out _), Is.True);
            Assert.That(soloProof!.Verify(anchor, out _, out _), Is.False);

            // Connect chain B -> A and C -> B: bidirectional attestation gossip exchanges all 3 root attestations.
            await hubB.ConnectToAsync(hubA, anchor);
            await hubC.ConnectToAsync(hubB, anchor);

            Assert.That(await Eventually(() => hubA.History.Attestations.Count >= 3 &&
                                               hubB.History.Attestations.Count >= 3 &&
                                               hubC.History.Attestations.Count >= 3),
                        Is.True,
                        "All 3 shareholder hubs should collect all 3 root attestations via peer gossip.");

            using var http = new HttpClient();

            foreach (var hub in new[] { hubA, hubB, hubC })
            {
                var stationProofText = await http.GetStringAsync($"{hub.BaseURI}RNs/{network.Id}/EVSEs/DE*GEF*E1*1/proof");
                Assert.That(RoamingNetworkProof.TryParse(stationProofText, out var stationProof, out var parseErr), Is.True, parseErr);
                Assert.That(stationProof!.Verify(anchor, out _, out var verifyErr), Is.True, $"Hub {hub.Holder} station proof failed: {verifyErr}");

                var offerProofText = await http.GetStringAsync($"{hub.BaseURI}RNs/{network.Id}/EVSEs/DE*GEF*E1*1/offerProof");
                Assert.That(RoamingNetworkProof.TryParse(offerProofText, out var offerProof, out parseErr), Is.True, parseErr);
                Assert.That(VerifiedChargingTariffOffers.TryVerify(anchor, offerProof!, "DE*GEF*E1*1", out _, out verifyErr), Is.True, $"Hub {hub.Holder} offer proof failed: {verifyErr}");
            }

            // Commit revision 1 on Alpha -> commits + each hub's new head attestation gossip across the mesh automatically.
            var head0 = hubA.History.Head.RoamingNetwork;
            var cs1   = SignByHolders(
                            head0.CreateChangeSet(
                                [ RoamingNetworkChange.UpdateProperty(head0, "dataSource", null, "https://rno-mesh.example/v1") ],
                                CreatedAt: Timestamp.Now
                            ),
                            network.Id,
                            "Alpha", "Beta"
                        );

            Assert.That(hubA.History.Commit(cs1).Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));

            Assert.That(await Eventually(() => new[] { hubA, hubB, hubC }.All(h =>
                            h.History.Head.Commit.Revision == 1 &&
                            h.History.VerifyHead(anchor, out _))),
                        Is.True,
                        "Revision 1 should reach quorum attestation on all 3 hubs automatically.");

        }

        #endregion

        #region Three_hubs_and_witness_service_co_sign_checkpoints_and_auto_compact_on_schedule()

        [Test]
        public async Task Three_hubs_and_witness_service_co_sign_checkpoints_and_auto_compact_on_schedule()
        {

            var network    = BuildQuorumNetworkWithGefKey(2, T0, out _, "Alpha", "Beta", "Gamma");
            var anchor     = AnchorOf(network);

            var witnessPub = POIPublicKey.From(Witness1CheckpointKey);
            var witnessSigner = new RoamingNetworkCommitSigner(Witness1CheckpointKey, witnessPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "witness-1.example");

            VerifyCheckpointSignatureDelegate MakeCheckpointVerifier(RoamingNetworkHistory History)
                => (cp, sig) => History.VerifyCertifiedOperatorCheckpointSignature(cp, sig) ||
                                (sig.Role == RoamingNetworkCommitSignatureRoles.Witness &&
                                 sig.KeyId == witnessPub.Id &&
                                 cp.VerifySignature(sig, witnessPub.Key, witnessPub.Id, out _));

            var retention = new RoamingNetworkHistoryRetention {
                                RetainCommits           = 1,
                                CompactAfterLogEntries  = Int64.MaxValue
                            };

            var archiveA = new RoamingNetworkHistoryMemoryArchive();
            var archiveB = new RoamingNetworkHistoryMemoryArchive();
            var archiveC = new RoamingNetworkHistoryMemoryArchive();

            var histA = StartSingleHolderHistory(network, "Alpha", new RoamingNetworkHistoryMemoryStore(), retention, archiveA);
            var histB = StartSingleHolderHistory(network, "Beta",  new RoamingNetworkHistoryMemoryStore(), retention, archiveB);
            var histC = StartSingleHolderHistory(network, "Gamma", new RoamingNetworkHistoryMemoryStore(), retention, archiveC);

            // Configure CPO price statement signer on Alpha so we also test price statement rollup into the scheduled checkpoint.
            var gefPub = POIPublicKey.From(GefSigningKey);
            histA.PriceStatementSigners = [ new RoamingNetworkCommitSigner(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.ChargingStationOperator, "DE*GEF") ];

            await using var hubA = new ShareholderHub("Alpha", histA, MakeCheckpointVerifier(histA));
            await using var hubB = new ShareholderHub("Beta",  histB, MakeCheckpointVerifier(histB));
            await using var hubC = new ShareholderHub("Gamma", histC, MakeCheckpointVerifier(histC));

            await hubB.ConnectToAsync(hubA, anchor, MakeCheckpointVerifier(histB));
            await hubC.ConnectToAsync(hubB, anchor, MakeCheckpointVerifier(histC));

            // Attach schedulers: Alpha proposes checkpoints every hour; Beta and Gamma co-sign peer checkpoints; all 3 auto-compact once RNO quorum + 1 witness signature hold.
            hubA.Scheduler = new RoamingNetworkCheckpointScheduler(histA, new RoamingNetworkCheckpointSchedulerOptions {
                                 MakeCheckpoints                        = true,
                                 CheckpointInterval                     = TimeSpan.FromSeconds(1),
                                 CoSignPeerCheckpoints                  = true,
                                 AutoCompact                            = true,
                                 RequiredWitnessSignaturesForCompaction = 1,
                                 TrustedWitnesses                       = [ new TrustedWitness("witness-1.example", witnessPub) ]
                             });
            hubB.Scheduler = new RoamingNetworkCheckpointScheduler(histB, new RoamingNetworkCheckpointSchedulerOptions {
                                 MakeCheckpoints                        = false,
                                 CoSignPeerCheckpoints                  = true,
                                 AutoCompact                            = true,
                                 RequiredWitnessSignaturesForCompaction = 1,
                                 TrustedWitnesses                       = [ new TrustedWitness("witness-1.example", witnessPub) ]
                             });
            hubC.Scheduler = new RoamingNetworkCheckpointScheduler(histC, new RoamingNetworkCheckpointSchedulerOptions {
                                 MakeCheckpoints                        = false,
                                 CoSignPeerCheckpoints                  = true,
                                 AutoCompact                            = true,
                                 RequiredWitnessSignaturesForCompaction = 1,
                                 TrustedWitnesses                       = [ new TrustedWitness("witness-1.example", witnessPub) ]
                             });

            var journalPath = Path.Combine(Path.GetTempPath(), $"poi-witness-journal-{Guid.NewGuid():N}.jsonl");

            try
            {

                using var journal  = new RoamingNetworkWitnessJournal(journalPath);
                var witnessHistory = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));
                var witnessService = new RoamingNetworkWitnessService(new RoamingNetworkWitness(witnessSigner, journal));
                await using var witnessNode = new WitnessNode(witnessService);

                await witnessService.FollowNetworkAsync(anchor, witnessHistory, hubB.WebSocketURI);

                // Publish a CPO price statement on Alpha and 3 commits across the mesh.
                Assert.That(histA.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.PriceStatus, nameof(EVSE), "DE*GEF*E1*1", SamplePriceStatusText("DE*GEF*T2"), Timestamp.Now.AddMinutes(-2), out _, out var statusErr), Is.EqualTo(POIStatusUpdateResult.Updated), statusErr);
                Assert.That(histA.PendingPriceStatements, Has.Count.EqualTo(1));

                for (var rev = 1; rev <= 3; rev++)
                {
                    var cur = histA.Head.RoamingNetwork;
                    var cs  = SignByHolders(
                                  cur.CreateChangeSet(
                                      [ RoamingNetworkChange.UpdateProperty(cur, "dataSource", null, $"https://rno.example/rev-{rev}") ],
                                      CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(rev)
                                  ),
                                  network.Id,
                                  "Alpha", "Beta"
                              );
                    Assert.That(histA.Commit(cs).Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));
                }

                Assert.That(await Eventually(() => histB.Head.Commit.Revision == 3 &&
                                                   histC.Head.Commit.Revision == 3 &&
                                                   witnessHistory.Head.Commit.Revision == 3),
                            Is.True,
                            "All hubs and the read-only witness peer should follow up to revision 3.");

                // Run Alpha's scheduler tick once CheckpointInterval (1s) elapsed -> creates checkpoint 0 at revision 3.
                var tick1 = hubA.Scheduler.Tick(Timestamp.Now.AddSeconds(2));
                Assert.That(tick1.CreatedCheckpoint, Is.Not.Null, tick1.ErrorResponse);
                Assert.That(tick1.CreatedCheckpoint!.Sequence, Is.Zero);
                Assert.That(tick1.CreatedCheckpoint.Revision, Is.EqualTo(3UL));
                Assert.That(tick1.CreatedCheckpoint.PriceStatementsSize, Is.EqualTo(1UL));

                // Beta & Gamma co-sign in role roamingNetworkOperator, WitnessService signs in role witness, and all signatures converge on all 3 hubs!
                Assert.That(await Eventually(() => new[] { histA, histB, histC }.All(h =>
                                h.LatestCheckpoint is RoamingNetworkCheckpoint cp &&
                                h.HasOperatorQuorumOnCheckpoint(cp) &&
                                cp.Signatures.Any(s => s.Role == RoamingNetworkCommitSignatureRoles.Witness && s.KeyId == witnessPub.Id))),
                            Is.True,
                            "Checkpoint 0 should gather RNO quorum + witness signature across all hubs.");

                // Check durable witness journal via GET ~/witness/journal.
                using var http = new HttpClient();
                var journalJSON = POIJSON.Read(await http.GetStringAsync($"{witnessNode.BaseURI}witness/journal")) as JObject;
                Assert.That(journalJSON?["entries"] as JArray, Has.Count.EqualTo(1));

                // Append revision 4 so checkpoint 0 (revision 3) is >= RetainCommits (1) behind Head (revision 4), triggering automatic compaction!
                var cur3 = histA.Head.RoamingNetwork;
                var cs4  = SignByHolders(
                               cur3.CreateChangeSet(
                                   [ RoamingNetworkChange.UpdateProperty(cur3, "dataSource", null, "https://rno.example/rev-4") ],
                                   CreatedAt: Timestamp.Now.AddSeconds(3)
                               ),
                               network.Id,
                               "Alpha", "Beta"
                           );
                var c4Result = histA.Commit(cs4);
                Assert.That(c4Result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), c4Result.ErrorResponse);
                Assert.That(await Eventually(() => histB.Head.Commit.Revision == 4 && histC.Head.Commit.Revision == 4), Is.True);

                hubA.Scheduler.Tick(Timestamp.Now.AddSeconds(4));
                hubB.Scheduler.Tick(Timestamp.Now.AddSeconds(4));
                hubC.Scheduler.Tick(Timestamp.Now.AddSeconds(4));

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(histA.Root.Revision,  Is.EqualTo(3UL));
                    Assert.That(histB.Root.Revision,  Is.EqualTo(3UL));
                    Assert.That(histC.Root.Revision,  Is.EqualTo(3UL));
                    Assert.That(archiveA.Segments,    Has.Count.EqualTo(1));
                    Assert.That(archiveB.Segments,    Has.Count.EqualTo(1));
                    Assert.That(archiveC.Segments,    Has.Count.EqualTo(1));
                }

            }
            finally
            {
                if (File.Exists(journalPath))
                    File.Delete(journalPath);
            }

        }

        #endregion

        #region Automatic_compaction_counts_only_verified_signatures_of_trusted_witness_organizations()

        /// <summary>
        /// Automatic compaction waits for the signatures of as many trusted witness organizations as asked for: the
        /// signature of a witness not trusted, one naming a trusted witness and its key that does not verify under that
        /// key, and a second witness of the same organization do not count (SPECIFICATION.md, sections 10.6 and 14.14).
        /// Compaction drops commits for good, so a signature anybody can make must not bring it about.
        /// </summary>
        [Test]
        public async Task Automatic_compaction_counts_only_verified_signatures_of_trusted_witness_organizations()
        {

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var archive    = new RoamingNetworkHistoryMemoryArchive();
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = Int64.MaxValue
                                                      },
                                                      archive);

            var keyA1      = POIPublicKey.From(Witness1CheckpointKey);
            var keyA2      = POIPublicKey.From(Witness1ReceiptKey);    // a second witness of organization A
            var keyB       = POIPublicKey.From(Witness2ReceiptKey);
            var keyC       = POIPublicKey.From(new Ed25519PrivateKeyParameters(Convert.FromHexString("9192939495969798999a9b9c9d9e9fa0a1a2a3a4a5a6a7a8a9aaabacadaeafb0"), 0));
            var keyX       = POIPublicKey.From(GefSigningKey);         // of a witness nobody here trusts

            static RoamingNetworkCommitSigner WitnessSigner(Ed25519PrivateKeyParameters Key, String KeyId, String Witness)
                => new (Key, KeyId, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, Witness);

            await using var scheduler = new RoamingNetworkCheckpointScheduler(history, new RoamingNetworkCheckpointSchedulerOptions {
                                                MakeCheckpoints                         = true,
                                                CheckpointInterval                      = TimeSpan.FromSeconds(1),
                                                CoSignPeerCheckpoints                   = false,
                                                RefreshAttestations                     = false,
                                                AutoCompact                             = true,
                                                RequiredWitnessSignaturesForCompaction  = 2,
                                                TrustedWitnesses                        = [
                                                                                              new TrustedWitness("witness-a1.example", keyA1),
                                                                                              new TrustedWitness("witness-a2.example", keyA2),
                                                                                              new TrustedWitness("witness-b.example",  keyB),
                                                                                              new TrustedWitness("witness-c.example",  keyC)
                                                                                          ],
                                                WitnessOrganizations                    = new Dictionary<String, String> {
                                                                                              ["witness-a1.example"] = "Organization A",
                                                                                              ["witness-a2.example"] = "Organization A"
                                                                                          }
                                            });

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            // Checkpoint 0 at revision 1, signed by the operator alone, which decides alone; revision 2 after it, so the
            // retention would let the history be compacted to it.
            Commit(1);

            var made       = scheduler.Tick(Timestamp.Now.AddSeconds(2));
            Assert.That(made.CreatedCheckpoint, Is.Not.Null, made.ErrorResponse);

            var checkpoint = made.CreatedCheckpoint!;

            Commit(2);

            void Witnessed(params RoamingNetworkCommitSignature[] Signatures)
                => Assert.That(history.TryAddCheckpointSignatures(checkpoint.Id,
                                                                  Signatures,
                                                                  // As a hub taking every witness signature it is sent.
                                                                  (_, _) => true,
                                                                  out _,
                                                                  out _,
                                                                  out var error),
                               Is.True,
                               error);

            Witnessed(
                WitnessSigner(GefSigningKey,         keyX. Id, "witness-x.example"). Sign(checkpoint),    // not trusted here
                WitnessSigner(GefSigningKey,         keyC. Id, "witness-c.example"). Sign(checkpoint),    // trusted, but not its signature
                WitnessSigner(Witness1CheckpointKey, keyA1.Id, "witness-a1.example").Sign(checkpoint),
                WitnessSigner(Witness1ReceiptKey,    keyA2.Id, "witness-a2.example").Sign(checkpoint)     // organization A again
            );

            var notYet     = scheduler.Tick(Timestamp.Now.AddSeconds(2));
            var rootBefore = history.Root.Revision;
            var archived   = archive.Segments.Count;

            Witnessed(WitnessSigner(Witness2ReceiptKey, keyB.Id, "witness-b.example").Sign(checkpoint));

            _ = scheduler.Tick(Timestamp.Now.AddSeconds(2));
            var compacted  = await Eventually(() => history.Root.Revision == 1);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Checkpoints.Single(held => held.Id == checkpoint.Id).Signatures.Count(signature => signature.Role == RoamingNetworkCommitSignatureRoles.Witness),  Is.EqualTo(5));
                Assert.That(notYet.Compacted,  Is.False, "compacted on the signatures of one trusted witness organization, an untrusted witness and a forged one");
                Assert.That(rootBefore,        Is.Zero);
                Assert.That(archived,          Is.Zero);
                Assert.That(compacted,         Is.True,  "not compacted on the signatures of two trusted witness organizations");
                Assert.That(archive.Segments,  Has.Count.EqualTo(1));
            }

        }

        #endregion

        #region A_history_compacts_by_default_only_to_checkpoints_its_retention_witnesses_signed()

        /// <summary>
        /// A history whose retention names compaction witnesses compacts by default, as by the size of its log, only to a
        /// checkpoint signed by as many trusted witness organizations as asked for, besides the quorum of the operator; until
        /// then it says that it waits for them, and says so once more when it no longer does (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public void A_history_compacts_by_default_only_to_checkpoints_its_retention_witnesses_signed()
        {

            var keyA1      = POIPublicKey.From(Witness1CheckpointKey);
            var keyA2      = POIPublicKey.From(Witness1ReceiptKey);    // a second witness of organization A
            var keyB       = POIPublicKey.From(Witness2ReceiptKey);

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = Int64.MaxValue,
                                                          Witnesses               = new CompactionWitnesses(
                                                                                        2,
                                                                                        [
                                                                                            new TrustedWitness("witness-a1.example", keyA1),
                                                                                            new TrustedWitness("witness-a2.example", keyA2),
                                                                                            new TrustedWitness("witness-b.example",  keyB)
                                                                                        ],
                                                                                        new Dictionary<String, String> {
                                                                                            ["witness-a1.example"] = "Organization A",
                                                                                            ["witness-a2.example"] = "Organization A"
                                                                                        }
                                                                                    )
                                                      });

            var told       = new List<(Boolean Waits, Int32 Witnessed)>();
            history.OnCompactionWitnesses += (_, waits, witnessed) => told.Add((waits, witnessed));

            static RoamingNetworkCommitSigner WitnessSigner(Ed25519PrivateKeyParameters Key, String KeyId, String Witness)
                => new (Key, KeyId, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, Witness);

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            // A checkpoint at revision 1, signed by the operator alone, which decides alone; revision 2 after it, so the
            // retention would let the history be compacted to it.
            Commit(1);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);
            Commit(2);

            void Witnessed(params RoamingNetworkCommitSignature[] Signatures)
                => Assert.That(history.TryAddCheckpointSignatures(checkpoint!.Id, Signatures, (_, _) => true, out _, out _, out var error),
                               Is.True,
                               error);

            Assert.That(history.Compact(out var error1), Is.True, error1);
            var unwitnessed      = (Root: history.Root.Revision, history.WaitsForCompactionWitnesses);

            Witnessed(WitnessSigner(Witness1CheckpointKey, keyA1.Id, "witness-a1.example").Sign(checkpoint!),
                      WitnessSigner(Witness1ReceiptKey,    keyA2.Id, "witness-a2.example").Sign(checkpoint!));

            Assert.That(history.Compact(out var error2), Is.True, error2);
            var oneOrganization  = (Root: history.Root.Revision, history.WaitsForCompactionWitnesses);

            Witnessed(WitnessSigner(Witness2ReceiptKey, keyB.Id, "witness-b.example").Sign(checkpoint!));

            Assert.That(history.Compact(out var error3), Is.True, error3);
            var twoOrganizations = (Root: history.Root.Revision, history.WaitsForCompactionWitnesses);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(unwitnessed,       Is.EqualTo((0UL, true)),  "compacted to a checkpoint no witness signed");
                Assert.That(oneOrganization,   Is.EqualTo((0UL, true)),  "compacted on the signatures of one trusted witness organization");
                Assert.That(twoOrganizations,  Is.EqualTo((1UL, false)), "not compacted on the signatures of two trusted witness organizations");
                Assert.That(told,              Is.EqualTo(new[] { (true, 0), (false, 0) }), "not told once when it began and once when it ceased to wait");
            }

        }

        #endregion

        #region A_history_without_checkpoints_drops_no_commits_while_its_retention_asks_for_witnesses()

        /// <summary>
        /// A history whose retention names compaction witnesses drops no commits while it has no checkpoint, as no witness
        /// signed anything there, and says that it waits for them; without witnesses asked for, it compacts to a commit on
        /// the line of its head as before (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public void A_history_without_checkpoints_drops_no_commits_while_its_retention_asks_for_witnesses()
        {

            RoamingNetworkHistory Started(CompactionWitnesses? Witnesses)
            {

                var network  = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
                var history  = StartSingleHolderHistory(network,
                                                        "Alpha",
                                                        new RoamingNetworkHistoryMemoryStore(),
                                                        new RoamingNetworkHistoryRetention {
                                                            RetainCommits           = 1,
                                                            CompactAfterLogEntries  = Int64.MaxValue,
                                                            Witnesses               = Witnesses
                                                        });

                for (var revision = 1; revision <= 3; revision++)
                {
                    var current    = history.Head.RoamingNetwork;
                    var changeSet  = SignByHolders(
                                         current.CreateChangeSet(
                                             [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{revision}") ],
                                             CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(revision)
                                         ),
                                         network.Id,
                                         "Alpha"
                                     );
                    var result     = history.Commit(changeSet);
                    Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
                }

                return history;

            }

            var waiting   = Started(new CompactionWitnesses(1, [ new TrustedWitness("witness-a.example", POIPublicKey.From(Witness1CheckpointKey)) ]));
            var told      = new List<(Boolean Waits, Int32 Witnessed)>();
            waiting.OnCompactionWitnesses += (_, waits, witnessed) => told.Add((waits, witnessed));

            var unasked   = Started(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(waiting.Checkpoints,                   Is.Empty);
                Assert.That(waiting.Compact(out var error1),       Is.True, error1);
                Assert.That(waiting.Root.Revision,                 Is.Zero, "commits were dropped though no witness signed anything");
                Assert.That(waiting.WaitsForCompactionWitnesses,   Is.True);
                Assert.That(told,                                  Is.EqualTo(new[] { (true, 0) }));

                Assert.That(unasked.Compact(out var error2),       Is.True, error2);
                Assert.That(unasked.Root.Revision,                 Is.GreaterThan(0UL), "without witnesses asked for, a history without checkpoints compacts as before");
                Assert.That(unasked.WaitsForCompactionWitnesses,   Is.False);
            }

        }

        #endregion

        #region Whether_a_history_waits_for_witnesses_is_found_without_compacting()

        /// <summary>
        /// Whether a history waits for the witnesses of its retention is found without compacting, as a history just loaded
        /// needs it: as a compaction would find it, told once, and once more when a witness signed - and nothing dropped
        /// (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public void Whether_a_history_waits_for_witnesses_is_found_without_compacting()
        {

            var key        = POIPublicKey.From(Witness1CheckpointKey);

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = Int64.MaxValue,
                                                          Witnesses               = new CompactionWitnesses(1, [ new TrustedWitness("witness-a.example", key) ])
                                                      });

            var told       = new List<(Boolean Waits, Int32 Witnessed)>();
            history.OnCompactionWitnesses += (_, waits, witnessed) => told.Add((waits, witnessed));

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            Commit(1);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);
            Commit(2);

            var before      = history.WaitsForCompactionWitnesses;
            var root        = history.Root.Id;
            var logEntries  = history.LogEntries;

            var found       = history.CheckCompactionWitnesses();
            var again       = history.CheckCompactionWitnesses();
            var logAfter    = history.LogEntries;

            Assert.That(history.TryAddCheckpointSignatures(checkpoint!.Id,
                                                           [ new RoamingNetworkCommitSigner(Witness1CheckpointKey, key.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "witness-a.example").Sign(checkpoint) ],
                                                           (_, _) => true,
                                                           out _,
                                                           out _,
                                                           out var signatureError),
                        Is.True,
                        signatureError);

            var noLonger    = history.CheckCompactionWitnesses();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(before,                              Is.False, "said to wait before anything found it out");
                Assert.That(found,                               Is.True);
                Assert.That(again,                               Is.True);
                Assert.That(noLonger,                            Is.False, "still said to wait once a witness signed");
                Assert.That(history.WaitsForCompactionWitnesses, Is.False);
                Assert.That(told,                                Is.EqualTo(new[] { (true, 0), (false, 0) }), "not told once when it began and once when it ceased to wait");
                Assert.That(history.Root.Id,                     Is.EqualTo(root), "compacted by finding it out");
                Assert.That(logAfter,                            Is.EqualTo(logEntries), "the log was written anew by finding it out");
            }

        }

        #endregion

        #region A_history_without_compaction_witnesses_compacts_to_the_checkpoints_of_the_operator_quorum()

        /// <summary>
        /// A history whose retention names no compaction witnesses compacts to a checkpoint carrying the quorum of the
        /// operator, and never says it waits for witnesses.
        /// </summary>
        [Test]
        public void A_history_without_compaction_witnesses_compacts_to_the_checkpoints_of_the_operator_quorum()
        {

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = Int64.MaxValue
                                                      });

            var told       = 0;
            history.OnCompactionWitnesses += (_, _, _) => told++;

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            Commit(1);
            Assert.That(history.TryMakeCheckpoint(out _, out var checkpointError), Is.True, checkpointError);
            Commit(2);

            Assert.That(history.Compact(out var error), Is.True, error);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Root.Revision,                 Is.EqualTo(1UL));
                Assert.That(history.WaitsForCompactionWitnesses,   Is.False);
                Assert.That(told,                                  Is.Zero);
            }

        }

        #endregion

        #region Automatic_compaction_compacts_to_a_witnessed_checkpoint_not_to_a_newer_one()

        /// <summary>
        /// Automatic compaction runs once a checkpoint carries the witness signatures asked for, and then compacts to the
        /// commit of such a checkpoint: not to that of a newer one the retention would allow as well, which no trusted
        /// witness signed (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public async Task Automatic_compaction_compacts_to_a_witnessed_checkpoint_not_to_a_newer_one()
        {

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var archive    = new RoamingNetworkHistoryMemoryArchive();
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = Int64.MaxValue
                                                      },
                                                      archive);

            var keyA       = POIPublicKey.From(Witness1CheckpointKey);
            var keyB       = POIPublicKey.From(Witness2ReceiptKey);

            static RoamingNetworkCommitSigner WitnessSigner(Ed25519PrivateKeyParameters Key, String KeyId, String Witness)
                => new (Key, KeyId, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, Witness);

            await using var scheduler = new RoamingNetworkCheckpointScheduler(history, new RoamingNetworkCheckpointSchedulerOptions {
                                                MakeCheckpoints                         = true,
                                                CheckpointInterval                      = TimeSpan.FromSeconds(1),
                                                CoSignPeerCheckpoints                   = false,
                                                RefreshAttestations                     = false,
                                                AutoCompact                             = true,
                                                RequiredWitnessSignaturesForCompaction  = 2,
                                                TrustedWitnesses                        = [
                                                                                              new TrustedWitness("witness-a.example", keyA),
                                                                                              new TrustedWitness("witness-b.example", keyB)
                                                                                          ]
                                            });

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            // Checkpoint 0 at revision 1 and checkpoint 1 at revision 2, neither witnessed yet: nothing is compacted.
            Commit(1);
            var first      = scheduler.Tick(Timestamp.Now.AddSeconds(2));
            Assert.That(first.CreatedCheckpoint,  Is.Not.Null, first.ErrorResponse);

            Commit(2);
            var second     = scheduler.Tick(Timestamp.Now.AddSeconds(4));
            Assert.That(second.CreatedCheckpoint, Is.Not.Null, second.ErrorResponse);

            // Revision 3: the retention now allows compacting to either checkpoint.
            Commit(3);

            var notYet     = scheduler.Tick(Timestamp.Now.AddSeconds(4));
            var rootBefore = history.Root.Revision;

            // The two trusted witnesses sign checkpoint 0 alone.
            Assert.That(history.TryAddCheckpointSignatures(first.CreatedCheckpoint!.Id,
                                                           [
                                                               WitnessSigner(Witness1CheckpointKey, keyA.Id, "witness-a.example").Sign(first.CreatedCheckpoint),
                                                               WitnessSigner(Witness2ReceiptKey,    keyB.Id, "witness-b.example").Sign(first.CreatedCheckpoint)
                                                           ],
                                                           (_, _) => true,
                                                           out _,
                                                           out _,
                                                           out var error),
                        Is.True,
                        error);

            var witnessed  = scheduler.Tick(Timestamp.Now.AddSeconds(4));
            var compacted  = await Eventually(() => history.Root.Revision != 0);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(notYet.Compacted,         Is.False, "compacted to an unwitnessed checkpoint");
                Assert.That(rootBefore,               Is.Zero);
                Assert.That(compacted,                Is.True,  $"not compacted on the signatures of two trusted witness organizations: {witnessed.ErrorResponse}");
                Assert.That(history.Root.Revision,    Is.EqualTo(1), "compacted beyond the witnessed checkpoint, to the commit of one no trusted witness signed");
                Assert.That(history.Root.Id,          Is.EqualTo(first.CreatedCheckpoint.CommitId));
                Assert.That(archive.Segments,         Has.Count.EqualTo(1));
            }

        }

        #endregion

        #region Compaction_by_the_size_of_its_log_drops_commits_only_to_a_checkpoint_with_the_operator_quorum()

        /// <summary>
        /// A history compacting by the size of its log drops commits only before the commit of a checkpoint carrying the
        /// quorum of the roaming network operator: signed by one of two holders, it keeps every commit; once the second
        /// one signed, it compacts to its commit (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public async Task Compaction_by_the_size_of_its_log_drops_commits_only_to_a_checkpoint_with_the_operator_quorum()
        {

            var network    = BuildQuorumNetworkWithGefKey(2, T0, out _, "Alpha", "Beta");
            var archive    = new RoamingNetworkHistoryMemoryArchive();
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = 4
                                                      },
                                                      archive);

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha", "Beta"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            Commit(1);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);

            // The log is long enough after these, but the checkpoint is signed by Alpha alone.
            Commit(2);
            Commit(3);
            Commit(4);

            var compactedEarly  = await Eventually(() => history.Root.Revision != 0, Attempts: 40);

            Assert.That(history.TryAddCheckpointSignatures(checkpoint!.Id,
                                                           [ HolderPartySigner(network.Id, "Beta").Sign(checkpoint) ],
                                                           (_, _) => true,
                                                           out _,
                                                           out _,
                                                           out var error),
                        Is.True,
                        error);

            Commit(5);

            var compacted       = await Eventually(() => history.Root.Revision != 0);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(compactedEarly,          Is.False, "commits dropped before a checkpoint without the quorum of the operator");
                Assert.That(compacted,               Is.True,  "not compacted to the checkpoint carrying the quorum");
                Assert.That(history.Root.Id,         Is.EqualTo(checkpoint.CommitId));
                Assert.That(archive.Segments,        Has.Count.EqualTo(1));
            }

        }

        #endregion

        #region A_scheduler_asking_for_witnesses_bounds_the_compaction_by_the_size_of_the_log_too()

        /// <summary>
        /// A scheduler asking for the signatures of trusted witnesses before compacting sets its check for the compaction
        /// by the size of the log, too, also when it does not compact itself: no commits are dropped before a checkpoint no
        /// trusted witness signed. Disposed, it gives the check back (SPECIFICATION.md, section 10.6).
        /// </summary>
        [Test]
        public async Task A_scheduler_asking_for_witnesses_bounds_the_compaction_by_the_size_of_the_log_too()
        {

            var network    = BuildQuorumNetworkWithGefKey(1, T0, out _, "Alpha");
            var history    = StartSingleHolderHistory(network,
                                                      "Alpha",
                                                      new RoamingNetworkHistoryMemoryStore(),
                                                      new RoamingNetworkHistoryRetention {
                                                          RetainCommits           = 1,
                                                          CompactAfterLogEntries  = 4
                                                      },
                                                      new RoamingNetworkHistoryMemoryArchive());

            var scheduler  = new RoamingNetworkCheckpointScheduler(history, new RoamingNetworkCheckpointSchedulerOptions {
                                 MakeCheckpoints                         = false,
                                 CoSignPeerCheckpoints                   = false,
                                 RefreshAttestations                     = false,
                                 AutoCompact                             = false,
                                 RequiredWitnessSignaturesForCompaction  = 1,
                                 TrustedWitnesses                        = [ new TrustedWitness("witness-a.example", POIPublicKey.From(Witness1CheckpointKey)) ]
                             });

            void Commit(Int32 Revision)
            {
                var current    = history.Head.RoamingNetwork;
                var changeSet  = SignByHolders(
                                     current.CreateChangeSet(
                                         [ RoamingNetworkChange.UpdateProperty(current, "dataSource", null, $"https://rno.example/rev-{Revision}") ],
                                         CreatedAt: Timestamp.Now.AddMinutes(-1).AddSeconds(Revision)
                                     ),
                                     network.Id,
                                     "Alpha"
                                 );
                var result     = history.Commit(changeSet);
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            Commit(1);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);

            // The quorum of the operator, but no witness.
            Assert.That(history.HasOperatorQuorumOnCheckpoint(checkpoint!), Is.True);

            Commit(2);
            Commit(3);
            Commit(4);

            var compactedEarly  = await Eventually(() => history.Root.Revision != 0, Attempts: 40);

            await scheduler.DisposeAsync();

            Commit(5);

            var compacted       = await Eventually(() => history.Root.Revision != 0);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(compactedEarly,          Is.False, "commits dropped before a checkpoint no trusted witness signed");
                Assert.That(compacted,               Is.True,  "the check of the scheduler stayed after it was disposed");
                Assert.That(history.Root.Id,         Is.EqualTo(checkpoint.CommitId));
            }

        }

        #endregion

        #region Witness_service_refuses_split_view_checkpoint_of_same_sequence()

        [Test]
        public void Witness_service_refuses_split_view_checkpoint_of_same_sequence()
        {

            var network       = BuildQuorumNetworkWithGefKey(2, T0, out _, "Alpha", "Beta");
            var anchor        = AnchorOf(network);
            var witnessPub    = POIPublicKey.From(Witness1CheckpointKey);
            var witnessSigner = new RoamingNetworkCommitSigner(Witness1CheckpointKey, witnessPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "witness-1.example");
            var journal       = new RoamingNetworkWitnessJournal();

            var hist1 = StartSingleHolderHistory(network, "Alpha");
            var hist2 = StartSingleHolderHistory(network, "Alpha");

            var cs1 = SignByHolders(
                          hist1.Head.RoamingNetwork.CreateChangeSet(
                              [ RoamingNetworkChange.UpdateProperty(hist1.Head.RoamingNetwork, "dataSource", null, "https://branch-1.example") ],
                              CreatedAt: T0.AddMinutes(1)
                          ),
                          network.Id,
                          "Alpha", "Beta"
                      );
            var cs2 = SignByHolders(
                          hist2.Head.RoamingNetwork.CreateChangeSet(
                              [ RoamingNetworkChange.UpdateProperty(hist2.Head.RoamingNetwork, "dataSource", null, "https://branch-2.example") ],
                              CreatedAt: T0.AddMinutes(1)
                          ),
                          network.Id,
                          "Alpha", "Beta"
                      );

            Assert.That(hist1.Commit(cs1).Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));
            Assert.That(hist2.Commit(cs2).Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));

            Assert.That(hist1.TryMakeCheckpoint(out var cp1, out var err1, CreatedAt: T0.AddMinutes(2)), Is.True, err1);
            Assert.That(hist2.TryMakeCheckpoint(out var cp2, out var err2, CreatedAt: T0.AddMinutes(2)), Is.True, err2);
            Assert.That(cp1!.Id, Is.Not.EqualTo(cp2!.Id));

            var refusals = new List<String>();
            var service  = new RoamingNetworkWitnessService(new RoamingNetworkWitness(witnessSigner, journal));
            service.OnWitnessRefusal += (_, _, reason) => refusals.Add(reason);

            service.RegisterHistory(anchor, hist1);
            Assert.That(journal.Entries, Has.Count.EqualTo(1));
            Assert.That(journal.Entries[0].CheckpointId, Is.EqualTo(cp1.Id));

            // Attempting to witness a conflicting sequence-0 checkpoint on hist2 must be refused by the shared journal!
            service.RegisterHistory(anchor, hist2);
            Assert.That(refusals, Has.Count.EqualTo(1));
            Assert.That(journal.Entries, Has.Count.EqualTo(1));
            Assert.That(hist2.LatestCheckpoint!.Signatures.Any(s => s.Role == RoamingNetworkCommitSignatureRoles.Witness), Is.False);

        }

        #endregion

        #region Two_independent_witness_services_issue_pre_session_price_publication_receipts_verified_by_PricePublication()

        [Test]
        public async Task Two_independent_witness_services_issue_pre_session_price_publication_receipts_verified_by_PricePublication()
        {

            var now     = Timestamp.Now;
            var network = BuildQuorumNetworkWithGefKey(2, now.AddMinutes(-10), out var gefPub, "Alpha", "Beta");
            var anchor  = AnchorOf(network);

            var hist = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));
            hist.AttestationSigners    = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];
            hist.CheckpointSigners     = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];
            hist.PriceStatementSigners = [ new RoamingNetworkCommitSigner(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.ChargingStationOperator, "DE*GEF") ];

            Assert.That(hist.TryAttest(out _, out var attErr, At: now.AddMinutes(-5)), Is.True, attErr);

            // Publish CPO price statement for DE*GEF*E1*1 selecting tariff DE*GEF*T2, and roll it into checkpoint 0.
            Assert.That(hist.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.PriceStatus, nameof(EVSE), "DE*GEF*E1*1", SamplePriceStatusText("DE*GEF*T2"), now.AddMinutes(-4), out _, out var stErr), Is.EqualTo(POIStatusUpdateResult.Updated), stErr);
            var cur = hist.Head.RoamingNetwork;
            var cs1 = SignByHolders(
                          cur.CreateChangeSet(
                              [ RoamingNetworkChange.UpdateProperty(cur, "dataSource", null, "https://cpo.example/poi") ],
                              CreatedAt: now.AddMinutes(-3)
                          ),
                          network.Id,
                          "Alpha", "Beta"
                      );
            Assert.That(hist.Commit(cs1).Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));
            Assert.That(hist.TryAttest(out _, out attErr, At: now.AddMinutes(-2)), Is.True, attErr);
            Assert.That(hist.TryMakeCheckpoint(out var cp0, out var cpErr, CreatedAt: now.AddMinutes(-2)), Is.True, cpErr);

            await using var rnoHub = new ShareholderHub("RNO", hist);

            // Map public HTTPS URLs (https://cpo.example/...) to the in-process Hermod test server.
            Uri ResolvePublicToLocal(Uri PublicURI)
                => new ($"http://127.0.0.1:{rnoHub.HTTPServer.TCPPort}{PublicURI.PathAndQuery}");

            var w1Key = POIPublicKey.From(Witness1ReceiptKey, NotBefore: now.AddDays(-1), NotAfter: now.AddDays(30), Usages: [ POIKeyUsages.WitnessPublications ]);
            var w2Key = POIPublicKey.From(Witness2ReceiptKey, NotBefore: now.AddDays(-1), NotAfter: now.AddDays(30), Usages: [ POIKeyUsages.WitnessPublications ]);

            var w1Service = new RoamingNetworkWitnessService(
                                PublicationSigner:  new RoamingNetworkPublicationWitnessSigner("witness-1", Witness1ReceiptKey, w1Key.Id, COSEAlgorithm.Ed25519),
                                PublicURLResolver:  ResolvePublicToLocal
                            );
            var w2Service = new RoamingNetworkWitnessService(
                                PublicationSigner:  new RoamingNetworkPublicationWitnessSigner("witness-2", Witness2ReceiptKey, w2Key.Id, COSEAlgorithm.Ed25519),
                                PublicURLResolver:  ResolvePublicToLocal
                            );

            var w1Hist = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));
            var w2Hist = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));

            await using var w1Node = new WitnessNode(w1Service);
            await using var w2Node = new WitnessNode(w2Service);

            await w1Service.FollowNetworkAsync(anchor, w1Hist, rnoHub.WebSocketURI);
            await w2Service.FollowNetworkAsync(anchor, w2Hist, rnoHub.WebSocketURI);

            Assert.That(await Eventually(() => w1Hist.LatestCheckpoint?.Id == cp0!.Id &&
                                               w2Hist.LatestCheckpoint?.Id == cp0.Id),
                        Is.True,
                        "Both independent witness services should follow up to checkpoint 0.");

            using var http = new HttpClient();

            // Non-public localhost URL must be rejected with 422 UnprocessableEntity!
            using var badResp = await http.PostAsync(
                                    $"{w1Node.BaseURI}witness/pricePublicationReceipts",
                                    new StringContent(
                                        new JObject(
                                            new JProperty("roamingNetworkId", network.Id.ToString()),
                                            new JProperty("EVSEId",           "DE*GEF*E1*1"),
                                            new JProperty("publicSourceURL",  "http://localhost/prices")
                                        ).ToString(),
                                        Encoding.UTF8,
                                        "application/json"
                                    )
                                );
            Assert.That((Int32) badResp.StatusCode, Is.EqualTo(422));

            // Request pre-session receipts from both witness HTTP endpoints over a public HTTPS URL.
            var publicPriceURL = $"https://cpo.example/RNs/{network.Id}/EVSEs/DE*GEF*E1*1/priceStatements";
            var reqBody        = new JObject(
                                     new JProperty("roamingNetworkId", network.Id.ToString()),
                                     new JProperty("EVSEId",           "DE*GEF*E1*1"),
                                     new JProperty("publicSourceURL",  publicPriceURL),
                                     new JProperty("chargingTariffId", "DE*GEF*T2")
                                 ).ToString();

            using var resp1 = await http.PostAsync($"{w1Node.BaseURI}witness/pricePublicationReceipts", new StringContent(reqBody, Encoding.UTF8, "application/json"));
            using var resp2 = await http.PostAsync($"{w2Node.BaseURI}witness/pricePublicationReceipts", new StringContent(reqBody, Encoding.UTF8, "application/json"));

            Assert.That((Int32) resp1.StatusCode, Is.EqualTo(201), await resp1.Content.ReadAsStringAsync());
            Assert.That((Int32) resp2.StatusCode, Is.EqualTo(201), await resp2.Content.ReadAsStringAsync());

            var body1 = (JObject) POIJSON.Read(await resp1.Content.ReadAsStringAsync())!;
            var body2 = (JObject) POIJSON.Read(await resp2.Content.ReadAsStringAsync())!;

            var receipt1   = body1["receipt"]!;
            var receipt2   = body2["receipt"]!;
            var tariffJSON = (JObject) body1["chargingTariff"]!;
            Assert.That(hist.TryGetPriceStatement(nameof(EVSE), "DE*GEF*E1*1", out var statement), Is.True);

            var policyJSON = new JObject(
                                 new JProperty("@context",              WitnessPublicationPolicy.JSONLDContext),
                                 new JProperty("requiredOrganizations", 2),
                                 new JProperty("witnesses", new JArray(
                                     new JObject(
                                         new JProperty("id",           "witness-1"),
                                         new JProperty("organization", "org-1"),
                                         new JProperty("role",         WitnessPublicationPolicy.WitnessRole),
                                         new JProperty("networks",     new JArray(network.Id.ToString())),
                                         new JProperty("keys",         new JArray(w1Key.ToJSON())),
                                         new JProperty("notBefore",    now.AddDays(-1).ToISO8601()),
                                         new JProperty("notAfter",     now.AddDays(30).ToISO8601()),
                                         new JProperty("clockErrorMs", 5000),
                                         new JProperty("endpoints",    new JArray("https://witness1.example/witness/pricePublicationReceipts"))
                                     ),
                                     new JObject(
                                         new JProperty("id",           "witness-2"),
                                         new JProperty("organization", "org-2"),
                                         new JProperty("role",         WitnessPublicationPolicy.WitnessRole),
                                         new JProperty("networks",     new JArray(network.Id.ToString())),
                                         new JProperty("keys",         new JArray(w2Key.ToJSON())),
                                         new JProperty("notBefore",    now.AddDays(-1).ToISO8601()),
                                         new JProperty("notAfter",     now.AddDays(30).ToISO8601()),
                                         new JProperty("clockErrorMs", 5000),
                                         new JProperty("endpoints",    new JArray("https://witness2.example/witness/pricePublicationReceipts"))
                                     )
                                 ))
                             );

            Assert.That(WitnessPublicationPolicy.TryParse(policyJSON, out var policy, out var polErr), Is.True, polErr);

            var chargingStarted = Timestamp.Now.AddSeconds(10);
            var verifyNow       = chargingStarted.AddSeconds(5);

            Assert.That(PricePublicationVerification.TryVerify(
                            [ receipt1, receipt2 ],
                            policy,
                            network.Id,
                            "DE*GEF*E1*1",
                            statement!.ToJSON(Embedded: true),
                            tariffJSON,
                            [ cp0! ],
                            chargingStarted,
                            verifyNow,
                            out var verification,
                            out var verErr
                        ),
                        Is.True,
                        verErr);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(verification!.Status,        Is.EqualTo("witnessed-before-signed-start"), String.Join("; ", verification.Receipts.Select(r => r.Detail)));
                Assert.That(verification.Organizations,  Is.EqualTo(new[] { "org-1", "org-2" }));
            }

        }

        #endregion

        #region Compaction_prunes_abandoned_unquorumed_conflicting_side_branch_and_keeps_archive_linear()

        [Test]
        public void Compaction_prunes_abandoned_unquorumed_conflicting_side_branch_and_keeps_archive_linear()
        {

            var now     = Timestamp.Now;
            var network = BuildQuorumNetworkWithGefKey(2, now.AddMinutes(-20), out var gefPub, "Alpha", "Beta");

            var archive   = new RoamingNetworkHistoryMemoryArchive();
            var retention = new RoamingNetworkHistoryRetention {
                                RetainCommits          = 1,
                                CompactAfterLogEntries = Int64.MaxValue
                            };

            var history = RoamingNetworkHistory.Start(
                              RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)),
                              Store:      new RoamingNetworkHistoryMemoryStore(),
                              Retention:  retention,
                              Archive:    archive
                          );

            history.CheckpointSigners = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];

            var genesisId = history.Root.Id;

            // Commit c1 (rev 1) common base.
            var cs1 = SignByHolders(
                          history.Head.RoamingNetwork.CreateChangeSet(
                              [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "https://base.example") ],
                              CreatedAt: now.AddMinutes(-15)
                          ),
                          network.Id,
                          "Alpha", "Beta"
                      );
            var c1 = history.Commit(cs1).Commit!;

            // Build a separate rogue history from the same genesis + c1 that updates DE*GEF.dataSource to conflicting values up to rev 6!
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(history.Head.RoamingNetwork, history.Head.Commit, out var rogueHistory, out var snapErr), Is.True, snapErr);
            var rogueCommits = new List<RoamingNetworkCommit>();

            for (var step = 1; step <= 5; step++)
            {
                var rogueNet = rogueHistory!.Head.RoamingNetwork;
                var gefBefore = rogueNet.GetChargingStationOperatorById(ChargingStationOperator_Id.Parse("DE*GEF"))!;
                var rogueCS = rogueNet.CreateChangeSet(
                                  [ RoamingNetworkChange.UpdateProperty(
                                        gefBefore,
                                        "dataSource",
                                        step == 1 ? null : JValue.CreateString($"https://rogue.example/{step - 1}"),
                                        JValue.CreateString($"https://rogue.example/{step}")) ],
                                  CreatedAt: now.AddMinutes(-14 + step)
                              ).Sign(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519);

                var committed = rogueHistory.Commit(rogueCS);
                Assert.That(committed.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), committed.ErrorResponse);
                rogueCommits.Add(committed.Commit!);
            }

            // Canonical branch on `history`: c2 (rev 2, canonical DE*GEF.dataSource) -> c3 (rev 3, checkpointed by 2-of-2 RNO quorum) -> c4 (rev 4).
            var net1 = history.Head.RoamingNetwork;
            var gef1 = net1.GetChargingStationOperatorById(ChargingStationOperator_Id.Parse("DE*GEF"))!;
            var c2   = history.Commit(
                           net1.CreateChangeSet(
                               [ RoamingNetworkChange.UpdateProperty(gef1, "dataSource", null, JValue.CreateString("https://canonical.example/1")) ],
                               CreatedAt: now.AddMinutes(-12)
                           ).Sign(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519)
                       ).Commit!;

            var net2 = history.Head.RoamingNetwork;
            var gef2 = net2.GetChargingStationOperatorById(ChargingStationOperator_Id.Parse("DE*GEF"))!;
            var c3   = history.Commit(
                           net2.CreateChangeSet(
                               [ RoamingNetworkChange.UpdateProperty(gef2, "dataSource", JValue.CreateString("https://canonical.example/1"), JValue.CreateString("https://canonical.example/2")) ],
                               CreatedAt: now.AddMinutes(-11)
                           ).Sign(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519)
                       ).Commit!;

            // Make RNO quorum checkpoint at c3 (rev 3).
            Assert.That(history.TryMakeCheckpoint(out var cp0, out var cpErr, CreatedAt: now.AddMinutes(-10)), Is.True, cpErr);
            Assert.That(history.HasOperatorQuorumOnCheckpoint(cp0!), Is.True);

            var net3 = history.Head.RoamingNetwork;
            var gef3 = net3.GetChargingStationOperatorById(ChargingStationOperator_Id.Parse("DE*GEF"))!;
            var c4   = history.Commit(
                           net3.CreateChangeSet(
                               [ RoamingNetworkChange.UpdateProperty(gef3, "dataSource", JValue.CreateString("https://canonical.example/2"), JValue.CreateString("https://canonical.example/3")) ],
                               CreatedAt: now.AddMinutes(-9)
                           ).Sign(GefSigningKey, gefPub.Id, COSEAlgorithm.Ed25519)
                       ).Commit!;

            // Now append all 5 rogue conflicting commits (reaching revision 6!) into `history`.
            foreach (var rogueCommit in rogueCommits)
                Assert.That(history.TryAppend(rogueCommit, out var appErr), Is.True, appErr);

            var rogueTip = rogueCommits[^1];
            Assert.That(rogueTip.Revision, Is.EqualTo(6UL));

            // Quorum-anchored head selection keeps c4 (rev 4, quorumAnchoredRevision 3) ahead of rogueTip (rev 6, quorumAnchoredRevision null)!
            Assert.That(history.Tips,                                  Has.Count.EqualTo(2));
            Assert.That(history.Head.Commit.Id,                        Is.EqualTo(c4.Id));
            Assert.That(history.QuorumAnchoredRevision(c4.Id, now),    Is.EqualTo(3L));
            Assert.That(history.QuorumAnchoredRevision(rogueTip.Id, now), Is.Null);

            // Compact! Root advances to c3 (checkpoint cp0), pruning the abandoned rogue side branch cleanly while keeping the archive segment linear!
            Assert.That(history.Compact(out var compactErr), Is.True, compactErr);

            var segment1 = archive.Load(1)!;
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(segment1.Base, out var replayed, out var replayErr), Is.True, replayErr);
            Assert.That(replayed!.TryAppend(segment1.Commits, out _, out var segAppendErr), Is.True, segAppendErr);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Root.Id,                               Is.EqualTo(c3.Id));
                Assert.That(history.Head.Commit.Id,                        Is.EqualTo(c4.Id));
                Assert.That(history.Tips,                                  Has.Count.EqualTo(1));
                Assert.That(history.TryGetCommit(rogueTip.Id, out _),      Is.False, "Rogue side branch tip must be pruned from memory.");
                Assert.That(history.TryGetArchivedCommit(rogueTip.Id, out _), Is.False, "Rogue side branch must NOT pollute the canonical archive.");
                Assert.That(segment1.Info.RootId,                          Is.EqualTo(genesisId));
                Assert.That(segment1.Info.EndId,                           Is.EqualTo(c3.Id));
                Assert.That(segment1.Info.CommitIds,                       Is.EqualTo(new[] { c1.Id, c2.Id, c3.Id }));
                Assert.That(replayed.Head.Commit.Id,                       Is.EqualTo(c3.Id));
            }

        }

        #endregion

        #region (private) GefDataSource(History, Old, New, CreatedAt, GefPublicKey)

        /// <summary>
        /// Commit to the given history a change set of the operator DE*GEF changing its data source.
        /// </summary>
        private static RoamingNetworkCommit GefDataSource(RoamingNetworkHistory  History,
                                                          String?                Old,
                                                          String                 New,
                                                          DateTimeOffset         CreatedAt,
                                                          POIPublicKey           GefPublicKey)
        {

            var network    = History.Head.RoamingNetwork;
            var gef        = network.GetChargingStationOperatorById(ChargingStationOperator_Id.Parse("DE*GEF"))!;

            var committed  = History.Commit(
                                 network.CreateChangeSet(
                                     [ RoamingNetworkChange.UpdateProperty(gef, "dataSource", Old is null ? null : JValue.CreateString(Old), JValue.CreateString(New)) ],
                                     CreatedAt: CreatedAt
                                 ).Sign(GefSigningKey, GefPublicKey.Id, COSEAlgorithm.Ed25519)
                             );

            Assert.That(committed.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), committed.ErrorResponse);

            return committed.Commit!;

        }

        #endregion

        #region A_pushed_conflicting_branch_forked_after_the_latest_quorum_backed_commit_becomes_the_head_by_its_revision_but_is_attested_only_deliberately()

        /// <summary>
        /// What a server allowed to push commits (POI_API.AuthorizeCommitPush) can still do although the head is
        /// quorum-anchored (POI3-ISSUES.md, S2 and S9, task "commit pushes between hubs"): a conflicting branch forked after
        /// the latest commit the quorum of the roaming network operator backs has the same quorum-anchored revision as the
        /// branch here, so its revision alone makes it the head. No checkpoint is made of it, and the attestation signers
        /// here, with nothing attested before, leave it unattested by themselves, as another tip equals it in its quorum
        /// rank: attested deliberately by the quorum, the pushed branch becomes quorum-backed and the branch here falls behind.
        /// </summary>
        [Test]
        public void A_pushed_conflicting_branch_forked_after_the_latest_quorum_backed_commit_becomes_the_head_by_its_revision_but_is_attested_only_deliberately()
        {

            var now      = Timestamp.Now;
            var network  = BuildQuorumNetworkWithGefKey(2, now.AddMinutes(-20), out var gefPub, "Alpha", "Beta");
            var history  = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));

            history.CheckpointSigners = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];

            // c1, backed by a checkpoint of the quorum.
            var c1 = history.Commit(
                         SignByHolders(
                             history.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "https://base.example") ],
                                 CreatedAt: now.AddMinutes(-15)
                             ),
                             network.Id,
                             "Alpha", "Beta"
                         )
                     ).Commit!;

            Assert.That(history.TryMakeCheckpoint(out var checkpoint1, out var checkpoint1Error, CreatedAt: now.AddMinutes(-14)), Is.True, checkpoint1Error);
            Assert.That(history.HasOperatorQuorumOnCheckpoint(checkpoint1!), Is.True);

            // The branch of the server pushing, from c1: three commits of DE*GEF.
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(history.Head.RoamingNetwork, history.Head.Commit, out var pushing, out var snapshotError), Is.True, snapshotError);

            var pushed = new List<RoamingNetworkCommit>();

            for (var step = 1; step <= 3; step++)
                pushed.Add(GefDataSource(pushing!, step == 1 ? null : $"https://pushed.example/{step - 1}", $"https://pushed.example/{step}", now.AddMinutes(-14 + step), gefPub));

            // The branch here: one commit of DE*GEF, conflicting with the pushed ones.
            var c2 = GefDataSource(history, null, "https://here.example/1", now.AddMinutes(-10), gefPub);

            Assert.That(history.TryAppend(pushed, out var appended, out var appendError), Is.True, appendError);

            var pushedTip = pushed[^1];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(appended,                                           Is.EqualTo(3));
                Assert.That(history.Tips,                                       Has.Count.EqualTo(2));
                Assert.That(history.QuorumAnchoredRevision(c2.Id,        now),  Is.EqualTo((Int64) c1.Revision));
                Assert.That(history.QuorumAnchoredRevision(pushedTip.Id, now),  Is.EqualTo((Int64) c1.Revision));
                Assert.That(history.Head.Commit.Id,                             Is.EqualTo(pushedTip.Id));
            }

            // No checkpoint is made of it: a checkpoint is of the latest commit all tips follow, c1, checkpointed already.
            Assert.That(history.TryMakeCheckpoint(out _, out var checkpoint2Error, CreatedAt: now.AddMinutes(-5)), Is.False);
            Assert.That(checkpoint2Error,                                       Is.EqualTo($"The latest checkpoint is of the commit '{c1.Id}' already!"));

            // Nor do the attestation signers attest it by themselves: nothing was attested here, and the other tip equals it
            // in its quorum rank.
            history.AttestationSigners = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.RefreshAttestations(Timestamp.Now),         Is.Empty);
                Assert.That(history.CurrentAttestations(Timestamp.Now),         Is.Empty);
            }

            // Attested deliberately by the quorum, the pushed branch is quorum-backed for good, and the branch here falls behind.
            Assert.That(history.TryAttest(out var attestations, out var attestError), Is.True, attestError);

            var attestedAt = Timestamp.Now;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(attestations!.Select(attestation => attestation.CommitId).Distinct(),  Is.EqualTo(new[] { pushedTip.Id }));
                Assert.That(history.QuorumAnchoredRevision(pushedTip.Id, attestedAt),  Is.EqualTo((Int64) pushedTip.Revision));
                Assert.That(history.QuorumAnchoredRevision(c2.Id,        attestedAt),  Is.EqualTo((Int64) c1.Revision));
                Assert.That(history.Head.Commit.Id,                             Is.EqualTo(pushedTip.Id));
            }

        }

        #endregion

        #region A_pushed_conflicting_branch_that_becomes_the_head_by_its_revision_is_not_attested_by_the_signers_by_themselves()

        /// <summary>
        /// A conflicting branch pushed by another server that becomes the head by its revision alone (POI3-ISSUES.md, task
        /// "commit pushes between hubs") is not attested by the attestation signers here by themselves, neither when it
        /// becomes the head nor when they refresh their attestations: it does not follow the commit they attested last.
        /// Once the quorum of the roaming network operator attests the pushed branch elsewhere, ranking it above that
        /// commit, they follow it by themselves.
        /// </summary>
        [Test]
        public void A_pushed_conflicting_branch_that_becomes_the_head_by_its_revision_is_not_attested_by_the_signers_by_themselves()
        {

            var now      = Timestamp.Now;
            var network  = BuildQuorumNetworkWithGefKey(2, now.AddMinutes(-20), out var gefPub, "Alpha", "Beta", "Gamma");
            var history  = RoamingNetworkHistory.Start(RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)));

            history.CheckpointSigners   = [ HolderPartySigner(network.Id, "Alpha"), HolderPartySigner(network.Id, "Beta") ];

            // Only one of the three holders attests here: its attestations alone are no quorum.
            history.AttestationSigners  = [ HolderPartySigner(network.Id, "Alpha") ];

            var c1 = history.Commit(
                         SignByHolders(
                             history.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "https://base.example") ],
                                 CreatedAt: now.AddMinutes(-15)
                             ),
                             network.Id,
                             "Alpha", "Beta"
                         )
                     ).Commit!;

            Assert.That(history.TryMakeCheckpoint(out _, out var checkpointError, CreatedAt: now.AddMinutes(-14)), Is.True, checkpointError);

            Assert.That(RoamingNetworkHistory.TryFromSnapshot(history.Head.RoamingNetwork, history.Head.Commit, out var pushing, out var snapshotError), Is.True, snapshotError);

            var pushed = new List<RoamingNetworkCommit>();

            for (var step = 1; step <= 3; step++)
                pushed.Add(GefDataSource(pushing!, step == 1 ? null : $"https://pushed.example/{step - 1}", $"https://pushed.example/{step}", now.AddMinutes(-14 + step), gefPub));

            // The head here, attested here when it became the head.
            var c2 = GefDataSource(history, null, "https://here.example/1", now.AddMinutes(-10), gefPub);

            Assert.That(history.CurrentAttestations(Timestamp.Now).Select(attestation => attestation.CommitId).Distinct(),  Is.EqualTo(new[] { c2.Id }));

            Assert.That(history.TryAppend(pushed, out var appended, out var appendError), Is.True, appendError);

            var pushedTip = pushed[^1];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(appended,                                           Is.EqualTo(3));
                Assert.That(history.Head.Commit.Id,                             Is.EqualTo(pushedTip.Id));
                Assert.That(history.CurrentAttestations(Timestamp.Now),         Is.Empty);
                Assert.That(history.RefreshAttestations(Timestamp.Now),         Is.Empty);
                Assert.That(history.QuorumAnchoredRevision(pushedTip.Id, Timestamp.Now),  Is.EqualTo((Int64) c1.Revision));
            }

            // The quorum of the two other holders attests the pushed branch elsewhere: ranked above the commit attested here
            // last, it is followed.
            pushing!.AttestationSigners = [ HolderPartySigner(network.Id, "Beta"), HolderPartySigner(network.Id, "Gamma") ];

            Assert.That(pushing.TryAttest(out var elsewhere, out var elsewhereError), Is.True, elsewhereError);

            foreach (var attestation in elsewhere!)
                Assert.That(history.TryAddAttestation(attestation, history.VerifyCertifiedOperatorAttestation, out var addError), Is.True, addError);

            var refreshed = history.RefreshAttestations(Timestamp.Now);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.QuorumAnchoredRevision(pushedTip.Id, Timestamp.Now),  Is.EqualTo((Int64) pushedTip.Revision));
                Assert.That(refreshed.Select(attestation => attestation.CommitId).Distinct(),  Is.EqualTo(new[] { pushedTip.Id }));
                Assert.That(refreshed.Select(attestation => attestation.KeyId).Distinct(),     Is.EqualTo(new[] { HolderPartySigner(network.Id, "Alpha").KeyId }));
            }

        }

        #endregion

        #region A_pushed_branch_without_any_quorum_holds_compaction_back_however_old_it_is()

        /// <summary>
        /// What a server allowed to push commits can still do where the quorum of the roaming network operator backs no
        /// commit, neither by a checkpoint nor by an attestation or by commit signatures (POI3-ISSUES.md, S2 and S9, task
        /// "commit pushes between hubs"): a conflicting branch forked more than MaxRevisionsBehindHead revisions below the
        /// head has the same quorum-anchored revision as the head, none, so compaction keeps it and the commit it forked from.
        /// </summary>
        [Test]
        public void A_pushed_branch_without_any_quorum_holds_compaction_back_however_old_it_is()
        {

            var now      = Timestamp.Now;
            var network  = BuildQuorumNetworkWithGefKey(2, now.AddMinutes(-30), out var gefPub, "Alpha", "Beta");
            var history  = RoamingNetworkHistory.Start(
                               RoamingNetwork.Parse(network.ToJSON(IncludeETags: false)),
                               Retention:  new RoamingNetworkHistoryRetention {
                                               RetainCommits           = 1,
                                               CompactAfterLogEntries  = Int64.MaxValue
                                           }
                           );

            history.MaxRevisionsBehindHead = 2;

            var c1 = history.Commit(
                         SignByHolders(
                             history.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "https://base.example") ],
                                 CreatedAt: now.AddMinutes(-25)
                             ),
                             network.Id,
                             "Alpha", "Beta"
                         )
                     ).Commit!;

            Assert.That(RoamingNetworkHistory.TryFromSnapshot(history.Head.RoamingNetwork, history.Head.Commit, out var pushing, out var snapshotError), Is.True, snapshotError);

            var pushedTip = GefDataSource(pushing!, null, "https://pushed.example/1", now.AddMinutes(-24), gefPub);

            RoamingNetworkCommit? here = null;

            for (var step = 1; step <= 6; step++)
                here = GefDataSource(history, step == 1 ? null : $"https://here.example/{step - 1}", $"https://here.example/{step}", now.AddMinutes(-20 + step), gefPub);

            Assert.That(history.TryAppend(pushedTip, out var appendError), Is.True, appendError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Tips,                                       Has.Count.EqualTo(2));
                Assert.That(history.Head.Commit.Id,                             Is.EqualTo(here!.Id));
                Assert.That(here.Revision - c1.Revision,                        Is.GreaterThan(history.MaxRevisionsBehindHead));
                Assert.That(history.QuorumAnchoredRevision(here.Id,      now),  Is.Null);
                Assert.That(history.QuorumAnchoredRevision(pushedTip.Id, now),  Is.Null);
            }

            history.Compact(out var compactError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.TryGetCommit(pushedTip.Id, out _),          Is.True,  compactError);
                Assert.That(history.Tips,                                       Has.Count.EqualTo(2));
                Assert.That(history.Root.Revision,                              Is.LessThanOrEqualTo(c1.Revision));
            }

        }

        #endregion

    }

}

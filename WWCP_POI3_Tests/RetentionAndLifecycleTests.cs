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

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.WWCP.POI.tests.Proofs;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Verifier
{

    /// <summary>
    /// WP 4.2 unit tests: durable KeyStatements across compaction and epochs, archived PriceStatements/StatusStatements
    /// and GDPR redaction, post-quantum CheckpointEvidenceRecords, emergency EpochRecovery, and general VerifiedAbsenceProofs
    /// (SPECIFICATION.md, sections 8.4, 8.6, 10.6 and 14.12–14.14).
    /// </summary>
    [TestFixture]
    public class RetentionAndLifecycleTests
    {

        private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.AddHours(-1).ToUnixTimeSeconds());

        private static (Ed25519PrivateKeyParameters Priv, POIPublicKey Pub) EdKey(Byte SeedByte,
                                                                                  String? Holder   = null,
                                                                                  String[]? Usages = null)
        {
            var seed = new Byte[32];
            Array.Fill(seed, SeedByte);
            var priv = new Ed25519PrivateKeyParameters(seed, 0);
            var pub  = POIPublicKey.From(priv, Holder: Holder, Usages: Usages, NotAfter: T0.AddYears(1));
            return (priv, pub);
        }

        private static (MLDsaPrivateKeyParameters Priv, POIPublicKey Pub) MLDsaKey(Byte SeedByte,
                                                                                   String? Holder   = null,
                                                                                   String[]? Usages = null)
        {
            var seed = new Byte[32];
            Array.Fill(seed, SeedByte);
            var priv = MLDsaPrivateKeyParameters.FromSeed(COSEAlgorithm.MLDsa65.MLDsaParameterSet!, seed);
            var pub  = POIPublicKey.From(priv, Holder: Holder, Usages: Usages, NotAfter: T0.AddYears(1));
            return (priv, pub);
        }


        /// <summary>
        /// A key statement of a commit staying behind in the ending epoch, as the operator did not have it when closing the
        /// epoch, is none of the next one (SPECIFICATION.md, sections 11.2 and 11.4): every server starts it with the same.
        /// </summary>
        [Test]
        public void A_key_statement_of_a_late_commit_stays_behind_in_the_ending_epoch()
        {

            var (id1Priv, id1Pub) = EdKey(0x21, Holder: "Alpha");
            var (id2Priv, id2Pub) = EdKey(0x22, Holder: "Alpha");
            var (sigPriv, sigPub) = EdKey(0x23, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);

            var network     = StationProofTests.NewNetwork();
            var rnoId       = network.Operator!.Id;
            var statement1  = RoamingNetworkKeyStatement.Create([ ((AsymmetricKeyParameter) id1Priv, COSEAlgorithm.Ed25519) ],
                                                                1, network.Id, rnoId, [ id1Pub ], T0, T0.AddDays(30));
            var statement2  = RoamingNetworkKeyStatement.Create([ ((AsymmetricKeyParameter) id1Priv, COSEAlgorithm.Ed25519),
                                                                  ((AsymmetricKeyParameter) id2Priv, COSEAlgorithm.Ed25519) ],
                                                                1, network.Id, rnoId, [ id2Pub ], T0.AddMinutes(5), T0.AddDays(30));

            var json        = network.ToJSON(IncludeETags: false);
            var operatorJSON = (JObject) json["operator"]!;
            operatorJSON.Remove("signingKeys");
            operatorJSON["identityKeys"]           = new JArray(id1Pub.ToJSON(Embedded: true));
            operatorJSON["keyStatement"]           = statement1.ToJSON(Embedded: true);
            operatorJSON["signingKeyCertificates"] = new JArray(RoamingNetworkSigningKeyCertificate.Create(id1Priv, COSEAlgorithm.Ed25519, rnoId, sigPub, T0).ToJSON(Embedded: true));

            Assert.That(RoamingNetwork.TryParse(json, out var withStatement, out var networkError),  Is.True, networkError);

            var history     = RoamingNetworkHistory.Start(withStatement!);
            var other       = RoamingNetworkHistory.Start(withStatement!);

            history.CheckpointSigners = [ new RoamingNetworkCommitSigner(sigPriv, sigPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoId.ToString()) ];

            // The operator closes the epoch without this commit.
            var party       = other.Head.RoamingNetwork.Operator!;
            var late        = other.Commit(other.Head.RoamingNetwork.CreateChangeSet([
                                               RoamingNetworkChange.UpdateProperty(party, "identityKeys",           null, new JArray(id2Pub.ToJSON(Embedded: true))),
                                               RoamingNetworkChange.UpdateProperty(party, "keyStatement",           null, statement2.ToJSON(Embedded: true)),
                                               RoamingNetworkChange.UpdateProperty(party, "signingKeyCertificates", null, new JArray(RoamingNetworkSigningKeyCertificate.Create(id2Priv, COSEAlgorithm.Ed25519, rnoId, sigPub, T0.AddMinutes(5)).ToJSON(Embedded: true)))
                                           ], CreatedAt: T0.AddMinutes(5)).
                                           Sign(sigPriv, sigPub.Id, COSEAlgorithm.Ed25519).
                                           Sign(id1Priv, id1Pub.Id, COSEAlgorithm.Ed25519).
                                           Sign(id2Priv, id2Pub.Id, COSEAlgorithm.Ed25519));

            Assert.That(late.Status,                                                                       Is.EqualTo(RoamingNetworkCommitStatus.Committed), late.ErrorResponse);
            Assert.That(history.TryCloseEpoch(new RoamingNetworkEpochProfiles(ETagHashAlgorithm.SHA512), out var final, out var closeError, T0.AddMinutes(6)),  Is.True, closeError);
            Assert.That(other.TryAddCheckpoint(final!, out var addError, (_, _) => true),                  Is.True, addError);
            Assert.That(history.TryStartNextEpoch(out var next,      out var startError),                  Is.True, startError);
            Assert.That(other.  TryStartNextEpoch(out var otherNext, out var otherStartError),             Is.True, otherStartError);

            static IEnumerable<String> Statements(RoamingNetworkHistory History)
                => History.KeyStatements().Select(statement => CanonicalJSON.Serialize(statement.ToJSON()));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Statements(other).Count(),   Is.EqualTo(2), "Both are known in the ending epoch.");
                Assert.That(Statements(next!),           Is.EqualTo(new[] { CanonicalJSON.Serialize(statement1.ToJSON()) }));
                Assert.That(otherNext!.Root.Id,          Is.EqualTo(next!.Root.Id));
                Assert.That(Statements(otherNext),       Is.EqualTo(Statements(next)));
            }

        }

        [Test]
        public void KeyStatements_And_CheckpointedStatements_Survive_Compaction_Reload_And_EpochTransition()
        {

            var (alphaId1Priv, alphaId1Pub) = EdKey(0x21, Holder: "Alpha");
            var (alphaId2Priv, alphaId2Pub) = EdKey(0x22, Holder: "Alpha");
            var (alphaSigPriv, alphaSigPub) = EdKey(0x23, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (gefSigPriv,   gefSigPub)   = EdKey(0x24, Usages: [ POIKeyUsages.PriceStatements, POIKeyUsages.StatusStatements ]);

            // Build initial network with keyStatement #1 (alphaId1) + DE*GEF signing key
            var baseNet = StationProofTests.NewNetwork();
            var netJson = baseNet.ToJSON(IncludeETags: false);
            var rnoId   = baseNet.Operator!.Id;
            var rnId    = baseNet.Id;

            var ks1 = RoamingNetworkKeyStatement.Create(
                          [ ((AsymmetricKeyParameter) alphaId1Priv, COSEAlgorithm.Ed25519) ],
                          1, rnId, rnoId, [ alphaId1Pub ],
                          T0, T0.AddDays(30));
            var cert1 = RoamingNetworkSigningKeyCertificate.Create(
                            alphaId1Priv, COSEAlgorithm.Ed25519, rnoId, alphaSigPub, T0);

            var op0Json = (JObject) netJson["operator"]!;
            op0Json.Remove("signingKeys");
            op0Json["identityKeys"]           = new JArray(alphaId1Pub.ToJSON(Embedded: true));
            op0Json["keyStatement"]           = ks1.ToJSON(Embedded: true);
            op0Json["signingKeyCertificates"] = new JArray(cert1.ToJSON(Embedded: true));

            var gefObj = netJson["chargingStationOperators"]!.Children<JObject>().Single(o => o["@id"]!.Value<String>() == "DE*GEF");
            gefObj["signingKeys"] = new JArray(gefSigPub.ToJSON(Embedded: true));

            Assert.That(RoamingNetwork.TryParse(netJson, out var net0, out var netErr), Is.True, netErr);

            var rnoSigner = new RoamingNetworkCommitSigner(alphaSigPriv, alphaSigPub.Id, COSEAlgorithm.Ed25519,
                                                           RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoId.ToString());
            var gefSigner = new RoamingNetworkCommitSigner(gefSigPriv, gefSigPub.Id, COSEAlgorithm.Ed25519,
                                                           RoamingNetworkCommitSignatureRoles.ChargingStationOperator, "DE*GEF");

            var store   = new RoamingNetworkHistoryMemoryStore();
            var archive = new RoamingNetworkHistoryMemoryArchive();

            var retention = new RoamingNetworkHistoryRetention { RetainCommits = 1, CompactAfterLogEntries = 1000 };
            var history   = RoamingNetworkHistory.Start(net0!, Store: store, Retention: retention, Archive: archive);
            history.CheckpointSigners       = [ rnoSigner ];
            history.PriceStatementSigners   = [ gefSigner ];
            history.StatusStatementSigners  = [ gefSigner ];

            // Rotate identity key in commit 1 -> ks2 signed by both alphaId1 (old) and alphaId2 (new)
            var ks2 = RoamingNetworkKeyStatement.Create(
                          [ ((AsymmetricKeyParameter) alphaId1Priv, COSEAlgorithm.Ed25519),
                            ((AsymmetricKeyParameter) alphaId2Priv, COSEAlgorithm.Ed25519) ],
                          1, rnId, rnoId, [ alphaId2Pub ],
                          T0.AddMinutes(5), T0.AddDays(30));
            var cert2 = RoamingNetworkSigningKeyCertificate.Create(
                            alphaId2Priv, COSEAlgorithm.Ed25519, rnoId, alphaSigPub, T0.AddMinutes(5));

            var curOp = history.Head.RoamingNetwork.Operator!;
            var c1Res = history.Commit(history.Head.RoamingNetwork.CreateChangeSet([
                            RoamingNetworkChange.UpdateProperty(curOp, "identityKeys",           null, new JArray(alphaId2Pub.ToJSON(Embedded: true))),
                            RoamingNetworkChange.UpdateProperty(curOp, "keyStatement",           null, ks2.ToJSON(Embedded: true)),
                            RoamingNetworkChange.UpdateProperty(curOp, "signingKeyCertificates", null, new JArray(cert2.ToJSON(Embedded: true)))
                        ], CreatedAt: T0.AddMinutes(5)).
                        Sign(alphaSigPriv, alphaSigPub.Id, COSEAlgorithm.Ed25519).
                        Sign(alphaId1Priv, alphaId1Pub.Id, COSEAlgorithm.Ed25519).
                        Sign(alphaId2Priv, alphaId2Pub.Id, COSEAlgorithm.Ed25519));
            Assert.That(c1Res.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), c1Res.ErrorResponse);

            // Emit a price statement & status statement and seal checkpoint 0 at revision 1!
            var pricesText = """{"prices":[{"chargingTariffId":"DE*GEF*T1","elements":[{"priceComponents":[{"type":"ENERGY","price":0.42,"stepSize":1}]}]}]}""";
            Assert.That(history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.PriceStatus, "EVSE", "DE*GEF*E1*1", pricesText,  T0.AddMinutes(6), out _, out var psErr), Is.EqualTo(POIStatusUpdateResult.Updated), psErr);
            Assert.That(history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status,      "EVSE", "DE*GEF*E1*1", "charging",  T0.AddMinutes(6), out _, out var ssErr), Is.EqualTo(POIStatusUpdateResult.Updated), ssErr);
            Assert.That(history.TryGetPriceStatement ("EVSE", "DE*GEF*E1*1", out var priceStmt),  Is.True);
            Assert.That(history.TryGetStatusStatement("EVSE", "DE*GEF*E1*1", out var statusStmt), Is.True);

            var cpBaseTime = Timestamp.Now.AddSeconds(1);
            Assert.That(history.TryMakeCheckpoint(out var cp0, out var cp0Err, CreatedAt: cpBaseTime), Is.True, cp0Err);

            // Advance two more commits + checkpoint 1 so cp0 (at revision 1) is compacted into archive segment 1!
            for (var step = 0; step < 2; step++)
            {
                var cur = history.Head.RoamingNetwork;
                var stepRes = history.Commit(cur.CreateChangeSet([
                                  RoamingNetworkChange.UpdateProperty(cur, "dataSource", null, $"step-{step}")
                              ], CreatedAt: cpBaseTime.AddSeconds(10 + step)).
                              Sign(alphaSigPriv, alphaSigPub.Id, COSEAlgorithm.Ed25519));
                Assert.That(stepRes.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), stepRes.ErrorResponse);
            }
            Assert.That(history.TryMakeCheckpoint(out var cp1, out var cp1Err, CreatedAt: cpBaseTime.AddSeconds(20)), Is.True, cp1Err);

            // Add one more commit so head is revision 4, RetainCommits = 1 -> compacts up to cp1 (revision 3)!
            {
                var cur = history.Head.RoamingNetwork;
                var afterRes = history.Commit(cur.CreateChangeSet([
                                   RoamingNetworkChange.UpdateProperty(cur, "dataSource", null, "after-cp1")
                               ], CreatedAt: cpBaseTime.AddSeconds(25)).
                               Sign(alphaSigPriv, alphaSigPub.Id, COSEAlgorithm.Ed25519));
                Assert.That(afterRes.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), afterRes.ErrorResponse);
            }

            Assert.That(history.Compact(out var compactErr), Is.True, compactErr);
            Assert.That(archive.Segments.Count, Is.EqualTo(1));

            // 1. Both ks1 and ks2 remain in history.KeyStatements() after compaction AND after store reload!
            var afterCompactKs = history.KeyStatements();
            Assert.That(afterCompactKs.Count, Is.EqualTo(2));
            Assert.That(RoamingNetworkKeyStatement.TryVerifyChain(afterCompactKs, [ [ alphaId1Pub.Id ] ], out var currentKs, out var holdersAfterCompact, out var chainErr, At: cpBaseTime.AddSeconds(30)),
                        Is.True, chainErr);
            Assert.That(CanonicalJSON.Serialize(currentKs!.ToJSON()), Is.EqualTo(CanonicalJSON.Serialize(ks2.ToJSON())));
            Assert.That(holdersAfterCompact!.ContainsKey(alphaId2Pub.Id), Is.True);

            // 2. Archived price & status statements of cp0 remain servable and provable via Archive fallback!
            Assert.That(history.TryGetPriceStatementProof(cp0!.Id, priceStmt!.Digest, out var archivedPriceProof, out var ppErr), Is.True, ppErr);
            Assert.That(archivedPriceProof!.Verify(cp0, out _), Is.True);

            Assert.That(history.TryGetStatusStatementProof(cp0.Id, statusStmt!.Digest, out var archivedStatusProof, out var spErr), Is.True, spErr);
            Assert.That(archivedStatusProof!.Verify(cp0, out _), Is.True);

            // 3. Reload from store + archive and transition to Epoch 2: ks1 -> ks2 chain STILL bridges original alphaId1 anchor!
            Assert.That(RoamingNetworkHistory.TryLoad(store, out var reloaded, out var loadErr, Retention: retention, Archive: archive), Is.True, loadErr);
            reloaded!.CheckpointSigners = [ rnoSigner ];
            Assert.That(reloaded.KeyStatements().Count, Is.EqualTo(2));

            Assert.That(reloaded.TryCloseEpoch(new RoamingNetworkEpochProfiles(ETagHashAlgorithm.SHA512), out _, out var closeErr, cpBaseTime.AddSeconds(40)), Is.True, closeErr);
            Assert.That(reloaded.TryStartNextEpoch(out var epoch2, out var ep2Err), Is.True, ep2Err);
            Assert.That(epoch2!.KeyStatements().Count, Is.EqualTo(2));
            Assert.That(RoamingNetworkKeyStatement.TryVerifyChain(epoch2.KeyStatements(), [ [ alphaId1Pub.Id ] ], out _, out _, out var ep2ChainErr, At: cpBaseTime.AddSeconds(45)),
                        Is.True, ep2ChainErr);

            // 3b. JSON, CBOR and checkpoint snapshots also preserve retained keyStatements across epochs!
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(epoch2.ToSnapshotJSON(), out var fromJsonSnap, out var jsonSnapErr), Is.True, jsonSnapErr);
            Assert.That(fromJsonSnap!.KeyStatements().Count, Is.EqualTo(2));
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(epoch2.ToSnapshotCBOR(), out var fromCborSnap, out var cborSnapErr), Is.True, cborSnapErr);
            Assert.That(fromCborSnap!.KeyStatements().Count, Is.EqualTo(2));
            Assert.That(reloaded.TryGetCheckpointSnapshotJSON(cp1!.Id, out var cpSnapJson, out var cpSnapErr), Is.True, cpSnapErr);
            Assert.That(RoamingNetworkHistory.TryFromCheckpointSnapshot(cpSnapJson!, out var fromCpSnap, out var fromCpSnapErr, VerifyCheckpointSignature: (_, _) => true), Is.True, fromCpSnapErr);
            Assert.That(fromCpSnap!.KeyStatements().Count, Is.EqualTo(2));

            // 4. GDPR archive redaction on Segment 1: erase ChargingStation DE*GEF*S1 while keeping checkpoint Merkle proofs verifiable!
            var seg1 = archive.Load(1)!;
            var seg1Json = seg1.ToJSON();
            Assert.That(ArchiveSegmentRedactor.TryRedact(
                            seg1Json,
                            [ new ArchiveRedactionTarget("ChargingStation", "DE*GEF*S1") ],
                            T0.AddMinutes(30),
                            "GDPR Art. 17 erasure request",
                            out var redactedSegJson,
                            out var redactErr),
                        Is.True, redactErr);

            Assert.That(redactedSegJson!["base"]!["roamingNetwork"], Is.Null);
            Assert.That(redactedSegJson["base"]!["prunedRoamingNetwork"], Is.Not.Null);

            // The statements of its EVSE are erased with the charging station: only their markers name it.
            var withoutMarkers = (JObject) redactedSegJson.DeepClone();
            foreach (var marker in withoutMarkers.Descendants().OfType<JProperty>().Where(property => property.Name == "redacted").ToArray())
                marker.Remove();

            Assert.That(CanonicalJSON.Serialize(withoutMarkers).Contains("DE*GEF*S1"),   Is.False);
            Assert.That(CanonicalJSON.Serialize(withoutMarkers).Contains("DE*GEF*E1*1"), Is.False);

            Assert.That(ArchiveSegmentRedactor.TryVerify(redactedSegJson, [ cp0, cp1! ], out var verifiedSeg, out var verifySegErr),
                        Is.True, verifySegErr);
            Assert.That(verifiedSeg!.BaseRedacted, Is.True);
            Assert.That(verifiedSeg.ArchivedPriceCheckpointCount, Is.EqualTo(1));
            Assert.That(verifiedSeg.ArchivedStatusCheckpointCount, Is.EqualTo(1));

        }


        [Test]
        public async Task AbsenceProofs_PostQuantumEvidenceRecords_And_EpochRecovery_VerifyEndToEnd()
        {

            var (alphaIdPriv, alphaIdPub) = EdKey(0x31, Holder: "Alpha");
            var (betaIdPriv,  betaIdPub)  = EdKey(0x32, Holder: "Beta");
            var (pqSignPriv,  pqSignPub)  = MLDsaKey(0x33, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (edSignPriv,  edSignPub)  = EdKey(0x34, Holder: "Beta",  Usages: [ POIKeyUsages.Party ]);
            var (wit1Priv,    wit1Pub)    = EdKey(0x35);
            var (wit2Priv,    wit2Pub)    = EdKey(0x36);
            var (pqBetaPriv,  pqBetaPub)  = MLDsaKey(0x37, Holder: "Beta", Usages: [ POIKeyUsages.Party ]);
            var (pqWit1Priv,  pqWit1Pub)  = MLDsaKey(0x38);

            var baseNet = StationProofTests.NewNetwork();
            var rnId    = baseNet.Id;
            var rnoId   = baseNet.Operator!.Id;
            var rnoStr  = rnoId.ToString();

            var orderedIds = new[] { alphaIdPub, betaIdPub }.OrderBy(k => k.Id, StringComparer.Ordinal).ToArray();
            var ks = RoamingNetworkKeyStatement.Create(
                         [ ((AsymmetricKeyParameter) alphaIdPriv, COSEAlgorithm.Ed25519),
                           ((AsymmetricKeyParameter) betaIdPriv,  COSEAlgorithm.Ed25519) ],
                         2, rnId, rnoId, orderedIds,
                         T0, T0.AddDays(30));

            var certAlpha  = RoamingNetworkSigningKeyCertificate.Create(alphaIdPriv, COSEAlgorithm.Ed25519, rnoId, pqSignPub, T0);
            var certBeta   = RoamingNetworkSigningKeyCertificate.Create(betaIdPriv,  COSEAlgorithm.Ed25519, rnoId, edSignPub, T0);
            var certBetaPQ = RoamingNetworkSigningKeyCertificate.Create(betaIdPriv,  COSEAlgorithm.Ed25519, rnoId, pqBetaPub, T0);
            var orderedCerts = new RoamingNetworkSigningKeyCertificate[] { certAlpha, certBeta, certBetaPQ }.OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).ToArray();

            var netJson = baseNet.ToJSON(IncludeETags: false);
            var opJson  = (JObject) netJson["operator"]!;
            opJson.Remove("signingKeys");
            opJson["minConsensus"]           = 2;
            opJson["identityKeys"]           = new JArray(orderedIds.Select(k => k.ToJSON(Embedded: true)));
            opJson["keyStatement"]           = ks.ToJSON(Embedded: true);
            opJson["signingKeyCertificates"] = new JArray(orderedCerts.Select(c => c.ToJSON(Embedded: true)));

            Assert.That(RoamingNetwork.TryParse(netJson, out var network, out var netErr), Is.True, netErr);

            var anchor = new RoamingNetworkTrustAnchor(
                             rnId,
                             [ URL.Parse("https://poi.example.org/RNs/rn1") ],
                             orderedIds.Select(k => (IEnumerable<String>) [ k.Id ]),
                             2);

            var rnoSignerA = new RoamingNetworkCommitSigner(pqSignPriv, pqSignPub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);
            var rnoSignerB = new RoamingNetworkCommitSigner(edSignPriv, edSignPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);
            var witSigner1 = new RoamingNetworkCommitSigner(wit1Priv,   wit1Pub.Id,   COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-1");
            var witSigner2 = new RoamingNetworkCommitSigner(wit2Priv,   wit2Pub.Id,   COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-2");

            var history = RoamingNetworkHistory.Start(network!);
            history.AttestationValidity = TimeSpan.FromHours(2);
            history.AttestationSigners  = [ rnoSignerA, rnoSignerB ];
            history.CheckpointSigners   = [ rnoSignerA, rnoSignerB, witSigner1, witSigner2 ];
            Assert.That(history.TryAttest(out _, out var attErr, T0.AddMinutes(1)), Is.True, attErr);

            Assert.That(history.TryMakeCheckpoint(out var cp0, out var cpErr, CreatedAt: T0.AddMinutes(2)), Is.True, cpErr);

            // 1. General Proof of Absence over HTTP POI_API & VerifiedAbsenceProof!
            var httpServer = new HTTPServer(
                                 IPAddress: IPv4Address.Localhost,
                                 TCPPort:   IPPort.Zero,
                                 AutoStart: true);
            var api = new POI_API(httpServer);
            try
            {
                api.AddRoamingNetworkHistory(history);

                using var http = new System.Net.Http.HttpClient();
                var port = httpServer.TCPPort;
                var url  = $"http://127.0.0.1:{port}/RNs/rn1/absenceProof?path=chargingStationOperators:DE*GEF/chargingPools:DE*GEF*P1/chargingStations:DE*GEF*S1&childArray=EVSEs&targetId=DE*GEF*E1*99";
                var resp = await http.GetAsync(url);
                Assert.That((Int32) resp.StatusCode, Is.EqualTo(200));

                var bodyText = await resp.Content.ReadAsStringAsync();
                Assert.That(RoamingNetworkProof.TryParse(bodyText, out var absProof, out var pErr), Is.True, pErr);

                var path = new[] {
                    new AbsencePathStep("chargingStationOperators", "DE*GEF"),
                    new AbsencePathStep("chargingPools",            "DE*GEF*P1"),
                    new AbsencePathStep("chargingStations",         "DE*GEF*S1")
                };

                Assert.That(VerifiedAbsenceProof.TryVerify(
                                anchor, absProof!, path, "EVSEs", [ "DE*GEF*E1*99" ],
                                out var verifiedAbs, out var absErr, T0.AddMinutes(3)),
                            Is.True, absErr);
                Assert.That(verifiedAbs!.Resolutions.Length, Is.EqualTo(1));
                Assert.That(verifiedAbs.Resolutions[0].ProofForm, Is.EqualTo("after-last"));
            }
            finally
            {
                await api.DisposeAsync();
                await httpServer.DisposeAsync();
            }

            // 2. Post-Quantum CheckpointEvidenceRecord (sha512 + ML-DSA-65 + Ed25519 + renewal chain)! Only the
            //    ML-DSA-65 signatures count by default, the Ed25519 ones are passed over (14.13).
            Assert.That(RoamingNetworkTrustContext.TryCreate(anchor, ks, orderedIds.Select(k => k.Id), out var trustCtx, out var tcErr, At: T0.AddMinutes(10)),
                        Is.True, tcErr);

            var er0Unsigned = CheckpointEvidenceRecord.BuildUnsignedContent(
                                  "rn1", 1, 2, 0, null,
                                  ETagHashAlgorithm.SHA512,
                                  [ "Ed25519", "ML-DSA-65" ],
                                  [ cp0! ],
                                  T0.AddMinutes(5));
            var er0Json = (JObject) er0Unsigned.DeepClone();
            er0Json["signatures"] = new JArray(
                CheckpointEvidenceRecord.Sign(er0Unsigned, pqSignPriv, pqSignPub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(5)),
                CheckpointEvidenceRecord.Sign(er0Unsigned, pqBetaPriv, pqBetaPub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(5)),
                CheckpointEvidenceRecord.Sign(er0Unsigned, edSignPriv, edSignPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(5)),
                CheckpointEvidenceRecord.Sign(er0Unsigned, pqWit1Priv, pqWit1Pub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.Witness,                "WITNESS-1", T0.AddMinutes(5)),
                CheckpointEvidenceRecord.Sign(er0Unsigned, wit1Priv,   wit1Pub.Id,   COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness,                "WITNESS-1", T0.AddMinutes(5))
            );

            Assert.That(CheckpointEvidenceRecord.TryParse(er0Json, out var er0, out var er0ParseErr), Is.True, er0ParseErr);
            var erPolicy = new CheckpointEvidencePolicy(
                               RequireOperatorQuorum: true,
                               Witnesses:             [ new TrustedWitness("WITNESS-1", wit1Pub),
                                                        new TrustedWitness("WITNESS-1", pqWit1Pub) ],
                               RequiredWitnesses:     1);
            Assert.That(er0!.TryVerify(trustCtx!, (JObject) netJson["operator"]!, [ cp0! ], erPolicy, out var verEr0, out var er0VerErr),
                        Is.True, er0VerErr);
            Assert.That(verEr0!.SignedByHolders.Length, Is.EqualTo(2));
            Assert.That(verEr0.WitnessedBy, Is.EquivalentTo(new[] { "WITNESS-1" }));

            // Renewal record sequence 1 chaining from er0.Digest!
            var er1Unsigned = CheckpointEvidenceRecord.BuildUnsignedContent(
                                  "rn1", 1, 3, 1, er0!.Digest,
                                  ETagHashAlgorithm.SHA512,
                                  [ "Ed25519", "ML-DSA-65" ],
                                  [ cp0! ],
                                  T0.AddMinutes(8));
            var er1Json = (JObject) er1Unsigned.DeepClone();
            er1Json["signatures"] = new JArray(
                CheckpointEvidenceRecord.Sign(er1Unsigned, pqSignPriv, pqSignPub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(8)),
                CheckpointEvidenceRecord.Sign(er1Unsigned, pqBetaPriv, pqBetaPub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(8)),
                CheckpointEvidenceRecord.Sign(er1Unsigned, edSignPriv, edSignPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(8)),
                CheckpointEvidenceRecord.Sign(er1Unsigned, pqWit1Priv, pqWit1Pub.Id, COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.Witness,                "WITNESS-1", T0.AddMinutes(8)),
                CheckpointEvidenceRecord.Sign(er1Unsigned, wit1Priv,   wit1Pub.Id,   COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness,                "WITNESS-1", T0.AddMinutes(8))
            );
            Assert.That(CheckpointEvidenceRecord.TryParse(er1Json, out var er1, out _), Is.True);
            Assert.That(er1!.TryVerify(trustCtx!, (JObject) netJson["operator"]!, [ cp0! ], erPolicy, out _, out var er1Err, PreviousRecord: er0),
                        Is.True, er1Err);

            // 3. Emergency EpochRecovery when Beta loses its identity key (1 surviving holder + 2 independent witnesses)!
            var (newAIdPriv,   newAIdPub)   = EdKey(0x41, Holder: "Alpha");
            var (newGIdPriv,   newGIdPub)   = EdKey(0x42, Holder: "Gamma");
            var (newGSigPriv,  newGSigPub)  = EdKey(0x43, Holder: "Gamma", Usages: [ POIKeyUsages.Party ]);
            var newOrderedIds = new[] { newAIdPub, newGIdPub }.OrderBy(k => k.Id, StringComparer.Ordinal).ToArray();

            var newKs = RoamingNetworkKeyStatement.Create(
                            [ ((AsymmetricKeyParameter) newAIdPriv, COSEAlgorithm.Ed25519),
                              ((AsymmetricKeyParameter) newGIdPriv, COSEAlgorithm.Ed25519) ],
                            2, rnId, rnoId, newOrderedIds,
                            T0.AddMinutes(12), T0.AddDays(30));

            var newCertAlpha = RoamingNetworkSigningKeyCertificate.Create(newAIdPriv, COSEAlgorithm.Ed25519, rnoId, pqSignPub,  T0.AddMinutes(12));
            var newCertGamma = RoamingNetworkSigningKeyCertificate.Create(newGIdPriv, COSEAlgorithm.Ed25519, rnoId, newGSigPub, T0.AddMinutes(12));
            var newCerts     = new RoamingNetworkSigningKeyCertificate[] { newCertAlpha, newCertGamma }.OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).ToArray();

            var newAnchor = new RoamingNetworkTrustAnchor(
                                rnId,
                                [ URL.Parse("https://poi.example.org/RNs/rn1") ],
                                newOrderedIds.Select(k => (IEnumerable<String>) [ k.Id ]),
                                2);
            var newAnchorEmbedded = newAnchor.ToJSON();
            newAnchorEmbedded.Remove("@context");

            var recNetJson = network!.ToJSON(IncludeETags: false);
            var recOpJson  = (JObject) recNetJson["operator"]!;
            recOpJson["identityKeys"]           = new JArray(newOrderedIds.Select(k => k.ToJSON(Embedded: true)));
            recOpJson["keyStatement"]           = newKs.ToJSON(Embedded: true);
            recOpJson["signingKeyCertificates"] = new JArray(newCerts.Select(c => c.ToJSON(Embedded: true)));
            Assert.That(RoamingNetwork.TryParse(recNetJson, out var recNetwork, out var recNetErr), Is.True, recNetErr);

            var ep2        = new RoamingNetworkEpoch(2, new RoamingNetworkEpochProfiles(ETagHashAlgorithm.SHA512, [ "Ed25519", "ML-DSA-65" ]));
            // Its new holders, Alpha and Gamma, confirm the content the new epoch starts with.
            var recGenesis = RoamingNetworkCommit.Genesis(recNetwork!, ep2).
                                 Sign(pqSignPriv,  pqSignPub.Id,  COSEAlgorithm.MLDsa65, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(12)).
                                 Sign(newGSigPriv, newGSigPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr, T0.AddMinutes(12));

            var recContent = new JObject(
                new JProperty("@context",         EpochRecovery.JSONLDContext),
                new JProperty("roamingNetworkId", "rn1"),
                new JProperty("abandonedEpoch",   1),
                new JProperty("newEpoch",         ep2.ToJSON(Embedded: true)),
                new JProperty("anchorCheckpoint", new JObject(
                    new JProperty("checkpointId", cp0!.Id.ToString()),
                    new JProperty("sequence",     cp0.Sequence),
                    new JProperty("commitId",     cp0.CommitId.ToString()),
                    new JProperty("revision",     cp0.Revision),
                    new JProperty("eTags",        new JArray(cp0.ETags.Select(e => e.ToJSON())))
                )),
                new JProperty("newAnchor",        newAnchorEmbedded),
                new JProperty("recoveryGenesis",  recGenesis.ToJSON()),
                new JProperty("newOperator",      recNetJson["operator"]!.DeepClone()),
                new JProperty("reason",           "Emergency recovery after loss of Beta HSM key"),
                new JProperty("signedAt",         T0.AddMinutes(12).ToISO8601()),
                new JProperty("validUntil",       T0.AddDays(7).ToISO8601())
            );

            var shSigBytes = COSEAlgorithm.Ed25519.Sign(EpochRecovery.GetSurvivingHolderSigningBytes(recContent, "Ed25519", alphaIdPub.Id), alphaIdPriv);
            var w1SigBytes = COSEAlgorithm.Ed25519.Sign(EpochRecovery.GetWitnessSigningBytes(recContent, "WITNESS-1", "Ed25519", wit1Pub.Id, T0.AddMinutes(12)), wit1Priv);
            var w2SigBytes = COSEAlgorithm.Ed25519.Sign(EpochRecovery.GetWitnessSigningBytes(recContent, "WITNESS-2", "Ed25519", wit2Pub.Id, T0.AddMinutes(12)), wit2Priv);

            var recFull = (JObject) recContent.DeepClone();
            recFull["survivingHolderSignatures"] = new JArray(new JObject(
                new JProperty("algorithm", "Ed25519"),
                new JProperty("keyId",     alphaIdPub.Id),
                new JProperty("value",     Convert.ToBase64String(shSigBytes))
            ));
            recFull["witnessSignatures"] = new JArray(
                new JObject(
                    new JProperty("witness",   "WITNESS-1"),
                    new JProperty("algorithm", "Ed25519"),
                    new JProperty("keyId",     wit1Pub.Id),
                    new JProperty("signedAt",  T0.AddMinutes(12).ToISO8601()),
                    new JProperty("value",     Convert.ToBase64String(w1SigBytes))
                ),
                new JObject(
                    new JProperty("witness",   "WITNESS-2"),
                    new JProperty("algorithm", "Ed25519"),
                    new JProperty("keyId",     wit2Pub.Id),
                    new JProperty("signedAt",  T0.AddMinutes(12).ToISO8601()),
                    new JProperty("value",     Convert.ToBase64String(w2SigBytes))
                )
            );

            Assert.That(EpochRecovery.TryParse(recFull, out var parsedRec, out var recParseErr), Is.True, recParseErr);
            var recPolicy = new EpochRecoveryPolicy(
                                Witnesses: [
                                    new RecoveryTrustedWitness("WITNESS-1", wit1Pub, "PTB Metrology"),
                                    new RecoveryTrustedWitness("WITNESS-2", wit2Pub, "ADAC Consumer")
                                ],
                                OldIdentityKeys:           orderedIds,
                                RequiredAnchorWitnesses:   2,
                                RequiredRecoveryWitnesses: 2,
                                RequiredSurvivingHolders:  1,
                                At:                        T0.AddMinutes(15));

            Assert.That(parsedRec!.TryVerify(anchor, cp0, recPolicy, out var verifiedRec, out var recVerErr,
                                             AnchorVersionJSON:   network!.ToJSON(),
                                             RecoveryVersionJSON: recNetwork!.ToJSON()),
                        Is.True, recVerErr);
            Assert.That(verifiedRec!.SignedByWitnesses, Is.EquivalentTo(new[] { "WITNESS-1", "WITNESS-2" }));

        }


        [Test]
        public async Task Scheduler_Tracks_CompactionWitnesses_And_Compacts_Keyless_Operator_History()
        {

            var (witPriv, witPub) = EdKey(0x41, Usages: [ POIKeyUsages.Party ]);
            var (gefPriv, gefPub) = EdKey(0x42, Usages: [ POIKeyUsages.Party ]);

            var baseNet = StationProofTests.NewNetwork();
            var netJson = baseNet.ToJSON(IncludeETags: false);
            var opJson  = (JObject) netJson["operator"]!;
            opJson.Remove("signingKeys");
            opJson.Remove("signingKeyCertificates");
            opJson.Remove("keyStatement");
            opJson.Remove("identityKeys");
            opJson.Remove("minConsensus");
            var gefObj = netJson["chargingStationOperators"]!.Children<JObject>().Single(o => o["@id"]!.Value<String>() == "DE*GEF");
            gefObj["signingKeys"] = new JArray(gefPub.ToJSON(Embedded: true));

            Assert.That(RoamingNetwork.TryParse(netJson, out var keylessNet, out var netErr), Is.True, netErr);

            var store     = new RoamingNetworkHistoryMemoryStore();
            var retention = new RoamingNetworkHistoryRetention { RetainCommits = 1, CompactAfterLogEntries = 1000 };
            var history   = RoamingNetworkHistory.Start(keylessNet!, Store: store, Retention: retention);

            var events = new List<(Boolean Waits, Int32 Witnessed)>();
            history.OnCompactionWitnesses += (_, waits, witnessed) => events.Add((waits, witnessed));

            await using var scheduler = new RoamingNetworkCheckpointScheduler(
                                            history,
                                            new RoamingNetworkCheckpointSchedulerOptions {
                                                MakeCheckpoints                       = true,
                                                CheckpointInterval                    = TimeSpan.FromMinutes(1),
                                                AutoCompact                           = true,
                                                RequiredWitnessSignaturesForCompaction = 1,
                                                TrustedWitnesses                      = [
                                                    new TrustedWitness("WIT-1", witPub)
                                                ],
                                                WitnessOrganizations                  = new Dictionary<String, String> {
                                                    ["WIT-1"] = "PTB"
                                                }
                                            });

            // Commit 1 and Commit 2 on keyless-operator network
            RoamingNetworkCommit_Id? commit1Id = null;
            for (var rev = 1; rev <= 2; rev++)
            {
                var cso = history.Head.RoamingNetwork.ChargingStationOperators.Single(o => o.Id.ToString() == "DE*GEF");
                var cs  = history.Head.RoamingNetwork.CreateChangeSet([
                              RoamingNetworkChange.UpdateProperty(cso, "homepage", null, $"https://gef-{rev}.example")
                          ], CreatedAt: T0.AddMinutes(rev)).Sign(gefPriv, gefPub.Id, COSEAlgorithm.Ed25519);
                var res = history.Commit(cs, At: T0.AddMinutes(rev));
                Assert.That(res.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed));
                if (rev == 1)
                    commit1Id = res.Commit!.Id;
            }

            Assert.That(history.TryMakeCheckpoint(out var cp1, out var cpErr, CommitId: commit1Id, CreatedAt: T0.AddMinutes(3)), Is.True, cpErr);

            // Tick before witness signs: cannot compact yet, WaitsForCompactionWitnesses becomes true and fires OnCompactionWitnesses!
            var tick1 = scheduler.Tick(T0.AddMinutes(4));
            Assert.That(tick1.Compacted,                     Is.False);
            Assert.That(history.WaitsForCompactionWitnesses, Is.True);
            Assert.That(events,                              Is.EqualTo(new[] { (true, 0) }));

            // Witness signs cp1 -> next Tick compacts keyless-operator history to cp1 and clears WaitsForCompactionWitnesses!
            var witSigner = new RoamingNetworkCommitSigner(witPriv, witPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "WIT-1");
            Assert.That(history.TryAddCheckpointSignatures(cp1!.Id, [ witSigner.Sign(cp1, T0.AddMinutes(5)) ], (_, _) => true, out _, out _, out var sigErr), Is.True, sigErr);

            var tick2 = scheduler.Tick(T0.AddMinutes(6));
            Assert.That(tick2.Compacted,                     Is.True, tick2.ErrorResponse);
            Assert.That(history.Root.Id,                     Is.EqualTo(cp1.CommitId));
            Assert.That(history.WaitsForCompactionWitnesses, Is.False);
            Assert.That(events,                              Is.EqualTo(new[] { (true, 0), (false, 0) }));

        }

    }

}

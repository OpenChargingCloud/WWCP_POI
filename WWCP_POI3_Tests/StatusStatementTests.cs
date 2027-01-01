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

using System.Security.Cryptography;
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Proofs
{

    /// <summary>
    /// Optional CPO-signed operational status statements, privacy-preserving reservation commitments, checkpoint proofs,
    /// and AFIR/SLA availability verification (SPECIFICATION.md, sections 12.6 and 14.11).
    /// </summary>
    [TestFixture]
    public class StatusStatementTests
    {

        #region Data

        private static readonly RoamingNetwork_Id           RN   = RoamingNetwork_Id.         Parse("rn1");
        private static readonly ChargingStationOperator_Id  GEF  = ChargingStationOperator_Id.Parse("DE*GEF");
        private static readonly ChargingStation_Id          S1   = ChargingStation_Id.        Parse("DE*GEF*S1");
        private static readonly EVSE_Id                     E11  = EVSE_Id.                   Parse("DE*GEF*E1*1");
        private static readonly String                      E11Text = "DE*GEF*E1*1";

        private DateTimeOffset t0;

        #endregion

        #region SetUp

        [SetUp]
        public void SetUp()
            => t0 = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.AddHours(-2).ToUnixTimeSeconds());

        #endregion

        #region Helpers

        private static RoamingNetworkHistory NewAttestedHistory(DateTimeOffset                  Now,
                                                                out RoamingNetworkTrustAnchor   TrustAnchor,
                                                                out RoamingNetworkCommitSigner  RNOSigner,
                                                                Boolean                         EnableStatusSigner = true)
        {

            var history  = PriceStatementTests.Attested(Now, out var identityKeyId, out _);
            history.PriceStatementSigners = [];

            if (EnableStatusSigner)
                history.StatusStatementSigners = [ PriceStatementTests.Signer(GEF) ];

            var rnoKeys  = TestParties.Key(TestParties.Party(history.Head.RoamingNetwork), POIKeyKind.Signing);
            RNOSigner    = new RoamingNetworkCommitSigner(rnoKeys.Private,
                                                          rnoKeys.Public.Id,
                                                          COSEAlgorithm.ES256,
                                                          RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator);

            history.CheckpointSigners = [ RNOSigner ];

            TrustAnchor  = new RoamingNetworkTrustAnchor(RN,
                                                         [ URL.Parse("https://poi.example.org/RNs/rn1") ],
                                                         [ [ identityKeyId ] ],
                                                         1);

            return history;

        }

        #endregion


        [Test]
        public void LiveStatusUpdates_StayZeroOverhead_WhenNoStatusSignerConfigured()
        {

            var history = NewAttestedHistory(t0, out _, out _, EnableStatusSigner: false);

            var updateResult = history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.Status,
                                                               nameof(EVSE),
                                                               E11Text,
                                                               "charging",
                                                               t0,
                                                               out var update,
                                                               out var updateError);

            Assert.That(updateResult,                     Is.EqualTo(POIStatusUpdateResult.Updated), updateError);
            Assert.That(update,                           Is.Not.Null);
            Assert.That(history.StatusStatements,         Is.Empty);
            Assert.That(history.PendingStatusStatements,  Is.Empty);

            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var cpError, CreatedAt: t0.AddMinutes(1)), Is.True, cpError);
            Assert.That(checkpoint!.StatusStatementsSize, Is.Zero);
            Assert.That(checkpoint.StatusStatementsRoot,  Is.Null);
            Assert.That(checkpoint.ToJSON()[RoamingNetworkCheckpoint.PropertyKeys.StatusStatements], Is.Null);

        }


        [Test]
        public void StatusStatement_ReservationPrivacy_RoundTripsAndRefusesInvalidShapes()
        {

            var (privateKey, publicKey) = TestParties.Key(TestParties.Party(GEF));
            var commitment              = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("salt-9921:DE-EMP-C123456")));
            var reservation             = new POIStatusReservation("RES-2026-0042",
                                                                   t0.AddMinutes(30),
                                                                   EMobilityProvider_Id.Parse("DE-EMP"),
                                                                   commitment);

            var s0 = RoamingNetworkStatusStatement.Create(privateKey,
                                                          publicKey.Id,
                                                          COSEAlgorithm.ES256,
                                                          RN,
                                                          nameof(EVSE),
                                                          E11Text,
                                                          "reserved",
                                                          0,
                                                          null,
                                                          AdminStatus: "operational",
                                                          Reservation: reservation,
                                                          SignedAt:    t0,
                                                          ValidFrom:   t0.AddSeconds(2),
                                                          ValidUntil:  t0.AddMinutes(30));

            var jsonText = s0.ToJSON().ToString();
            Assert.That(RoamingNetworkStatusStatement.TryParse(jsonText, out var parsedJSON, out var parseError), Is.True, parseError);
            Assert.That(parsedJSON!.Digest,                           Is.EqualTo(s0.Digest));
            Assert.That(parsedJSON.Reservation,                       Is.EqualTo(reservation));
            Assert.That(parsedJSON.TryVerify([ publicKey ], out var verifyError, t0.AddMinutes(5)), Is.True, verifyError);

            var cborBytes = s0.ToCBOR().ToByteArray(CBORWriterOptions.Canonical);
            Assert.That(RoamingNetworkStatusStatement.TryParse(CBORValue.Parse(cborBytes), out var parsedCBOR, out var cborError), Is.True, cborError);
            Assert.That(parsedCBOR!.Digest, Is.EqualTo(s0.Digest));

            // Refusal: reservation attached when status != "reserved"
            var badStatus = s0.ToJSON();
            badStatus["status"] = "available";
            Assert.That(RoamingNetworkStatusStatement.TryParse(badStatus, out _, out _), Is.False);

            // Refusal: EVSE-only status "doorNotClosed" on a ChargingStation
            var badEntityStatus = s0.ToJSON();
            badEntityStatus.Remove("reservation");
            badEntityStatus["entityType"] = nameof(ChargingStation);
            badEntityStatus["entityId"]   = S1.ToString();
            badEntityStatus["status"]     = "doorNotClosed";
            Assert.That(RoamingNetworkStatusStatement.TryParse(badEntityStatus, out _, out _), Is.False);

            // Refusal: key restricted to priceStatements cannot sign statusStatements
            var priceOnlyKey = new POIPublicKey(publicKey.Key,
                                                Usages: [ POIKeyUsages.PriceStatements ]);
            Assert.That(s0.TryVerify([ priceOnlyKey ], out var usageError), Is.False);
            Assert.That(usageError, Does.Contain(POIKeyUsages.StatusStatements));

            var statusScopedKey = new POIPublicKey(publicKey.Key,
                                                   Usages: [ POIKeyUsages.StatusStatements ]);
            Assert.That(s0.TryVerify([ statusScopedKey ], out var okError), Is.True, okError);

        }


        [Test]
        public void A_reservation_names_its_eMobilityProviderId_in_canonical_form()
        {

            var (privateKey, publicKey) = TestParties.Key(TestParties.Party(GEF));
            var commitment              = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("salt-9921:DE-EMP-C123456")));

            // Given as DE*EMP, written as DE-EMP.
            var statement = RoamingNetworkStatusStatement.Create(privateKey,
                                                                 publicKey.Id,
                                                                 COSEAlgorithm.ES256,
                                                                 RN,
                                                                 nameof(EVSE),
                                                                 E11Text,
                                                                 "reserved",
                                                                 0,
                                                                 null,
                                                                 Reservation: new POIStatusReservation("RES-2026-0042",
                                                                                                       t0.AddMinutes(30),
                                                                                                       EMobilityProvider_Id.Parse("DE*EMP"),
                                                                                                       commitment),
                                                                 SignedAt:    t0,
                                                                 ValidFrom:   t0.AddSeconds(2),
                                                                 ValidUntil:  t0.AddMinutes(30));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(statement.ToJSON()["reservation"]!["eMobilityProviderId"]!.Value<String>(),  Is.EqualTo("DE-EMP"));
                Assert.That(RoamingNetworkStatusStatement.TryParse(statement.ToJSON(), out _, out var parseError),  Is.True, parseError);

                foreach (var notCanonical in new[] { "DE*EMP", "DEEMP" })
                {

                    var json = statement.ToJSON();
                    json["reservation"]!["eMobilityProviderId"] = notCanonical;

                    Assert.That(RoamingNetworkStatusStatement.TryParse(json, out var parsed, out var error),  Is.False, notCanonical);
                    Assert.That(parsed,  Is.Null);
                    Assert.That(error,   Does.Contain("The eMobilityProviderId of a status reservation must be a canonical e-mobility provider identification!"));

                }

            }

        }


        [Test]
        public void A_verified_station_refuses_status_statements_further_apart_than_a_server_takes()
        {

            var history = NewAttestedHistory(Timestamp.Now, out var trustAnchor, out _, EnableStatusSigner: true);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out var proofErr), Is.True, proofErr);
            Assert.That(VerifiedChargingStation.TryVerify(trustAnchor, proof!, out var verifiedStation, out var vsErr, EVSEId: E11Text, At: Timestamp.Now), Is.True, vsErr);

            var (privateKey, publicKey) = TestParties.Key(TestParties.Party(GEF));

            RoamingNetworkStatusStatement Statement(UInt64 Sequence, String? Previous, Int32 Minute)

                => RoamingNetworkStatusStatement.Create(privateKey,
                                                        publicKey.Id,
                                                        COSEAlgorithm.ES256,
                                                        RN,
                                                        nameof(EVSE),
                                                        E11Text,
                                                        "available",
                                                        Sequence,
                                                        Previous,
                                                        AdminStatus: "operational",
                                                        SignedAt:    t0.AddMinutes(Minute),
                                                        ValidFrom:   t0.AddMinutes(Minute));

            var first   = Statement(0, null, 0);
            var beyond  = Statement(RoamingNetworkHistory.MaxStatusStatementSequenceGap + 1, first.Digest, 1);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(verifiedStation!.TryVerifyStatusStatements([ first, beyond ], out var statuses, out var error),  Is.False);
                Assert.That(statuses,  Is.Null);
                Assert.That(error,     Is.EqualTo($"The status statement 1000001 of the EVSE '{E11Text}' lies more than 1000000 beyond the one before, 0!"));
            }

        }


        /// <summary>
        /// A status statement's sequence is at most 2^53 - 1 (SPECIFICATION.md, section 12.1); beyond it, also beyond what a
        /// 64-bit integer holds, it is refused in the same words.
        /// </summary>
        [Test]
        public void A_status_statement_sequence_beyond_2_53_minus_1_is_refused_as_invalid()
        {

            var history = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            history.StatusStatementSigners = [ PriceStatementTests.Signer(GEF) ];

            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s0, out var err0, Status: "available", AdminStatus: "operational", At: t0), Is.True, err0);

            var text = s0!.ToJSON().ToString();

            Assert.That(text, Does.Contain("\"sequence\": 0"));

            using (Assert.EnterMultipleScope())
            {
                foreach (var sequence in new[] { "9007199254740992", "9223372036854775808", "18446744073709551615" })
                {
                    Assert.That(RoamingNetworkStatusStatement.TryParse(text.Replace("\"sequence\": 0", "\"sequence\": " + sequence), out _, out var error), Is.False, sequence);
                    Assert.That(error,                                                                                                       Is.EqualTo("Missing or invalid sequence!"), sequence);
                }
            }

        }


        [Test]
        public void Checkpoints_WitnessVerification_AndStorePersistence_ProveStatusStatements()
        {

            using var store = new RoamingNetworkHistoryMemoryStore();
            var history     = RoamingNetworkHistory.Start(StationProofTests.NewNetwork(), Store: store);
            history.StatusStatementSigners = [ PriceStatementTests.Signer(GEF) ];

            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s0, out var err0, Status: "available", AdminStatus: "operational", At: t0), Is.True, err0);
            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s1, out var err1, Status: "charging",  AdminStatus: "operational", At: t0.AddMinutes(5)), Is.True, err1);
            Assert.That(s1!.Follows(s0!), Is.True);

            Assert.That(history.TryMakeCheckpoint(out var cp, out var cpErr, CreatedAt: t0.AddMinutes(10)), Is.True, cpErr);
            Assert.That(cp!.StatusStatementsSize, Is.EqualTo(2UL));
            Assert.That(cp!.StatusStatementsRoot, Is.Not.Null);

            Assert.That(history.TryGetStatusStatementProof(cp!.Id, s0.Digest, out var proof0, out var proofErr0), Is.True, proofErr0);
            Assert.That(proof0!.Verify(cp, out var verifyErr0), Is.True, verifyErr0);

            var roundTrippedProofText = proof0.ToJSON().ToString();
            Assert.That(RoamingNetworkStatusStatementProof.TryParse(roundTrippedProofText, out var reparsedProof, out var reparseErr), Is.True, reparseErr);
            Assert.That(reparsedProof!.Verify(cp, out _), Is.True);

            // A checkpoint made before a statement it names proves nothing, one made when the later of them was signed does.
            foreach (var (createdAt, isProven) in new[] { (s1.SignedAt, true), (s1.SignedAt.AddMilliseconds(-1), false) })
            {

                var other      = RoamingNetworkCheckpoint.Create(cp.RoamingNetworkId, cp.Epoch, 0, null, history.Head.Commit, [ history.Head.Commit ], createdAt, StatusStatements: [ s0, s1 ]);
                Assert.That(history.TryGetStatusStatementProof(cp.Id, s1.Digest, out var proof1, out var proofErr1), Is.True, proofErr1);

                var otherJSON  = proof1!.ToJSON();
                otherJSON["checkpointId"] = other.Id.ToString();
                Assert.That(RoamingNetworkStatusStatementProof.TryParse(otherJSON.ToString(), out var otherProof, out var otherErr), Is.True, otherErr);

                Assert.That(otherProof!.Verify(other, out var timeErr), Is.EqualTo(isProven), timeErr);
                Assert.That(timeErr, Is.EqualTo(isProven ? null : $"Status statement '{s1.Digest}' was signed after checkpoint '{other.Id}' was created!"));

            }

            // Witness refuses to sign until checkpoint statusStatements are checked!
            var witnessHistory = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());
            Assert.That(witnessHistory.TryAddCheckpoint(cp, out var wAddErr), Is.True, wAddErr);

            var (wPriv, wPub)  = TestParties.Key(new POIPartyId(nameof(RoamingNetworkWitness), "witness-1"), POIKeyKind.Signing);
            using var journal1 = new RoamingNetworkWitnessJournal();
            var witness        = new RoamingNetworkWitness(new RoamingNetworkCommitSigner(wPriv, wPub.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.Witness, "witness-1"),
                                                           journal1);

            Assert.That(witnessHistory.TryWitness(cp.Id, witness, out _, out _, out var uncheckedWitnessErr, t0.AddMinutes(11)), Is.False);
            Assert.That(uncheckedWitnessErr, Does.Contain("status statements"));

            Assert.That(witnessHistory.TryAddCheckpointStatusStatements(cp.Id, [ s1, s0 ], out var addCpStErr), Is.True, addCpStErr);
            Assert.That(witnessHistory.TryWitness(cp.Id, witness, out _, out var witnessSig, out var witnessErr, t0.AddMinutes(11)), Is.True, witnessErr);
            Assert.That(witnessSig, Is.Not.Null);

            // Store reload preserves current chain and checkpoint status statement proofs!
            Assert.That(RoamingNetworkHistory.TryLoad(store, out var reloaded, out var loadErr), Is.True, loadErr);
            Assert.That(reloaded!.TryGetStatusStatement(nameof(EVSE), E11Text, out var currentReloaded), Is.True);
            Assert.That(currentReloaded!.Digest, Is.EqualTo(s1.Digest));
            Assert.That(reloaded.TryGetStatusStatementProof(cp.Id, s1.Digest, out var reloadedProof, out _), Is.True);
            Assert.That(reloadedProof!.Verify(cp, out _), Is.True);

        }


        [Test]
        public void PointInTimeAndAFIRAvailabilityAudit_VerifyUptimeDowntimeGapsAndWitnessQuorum()
        {

            var history = NewAttestedHistory(Timestamp.Now, out var trustAnchor, out _, EnableStatusSigner: true);

            // 60-minute window [t0, t0 + 60m):
            // [t0 +  0m, t0 + 25m) -> available / operational  (25m UP)
            // [t0 + 25m, t0 + 40m) -> reserved  / operational  (15m UP, with reservation commitment)
            // [t0 + 40m, t0 + 50m) -> outOfOrder / operational (10m DOWN, validUntil = t0 + 50m)
            // [t0 + 50m, t0 + 55m) -> uncovered gap!           ( 5m UNKNOWN)
            // [t0 + 55m, t0 + 60m) -> charging  / operational  ( 5m UP)
            // Total = 60m (3,600,000 ms): UP = 45m (2,700,000 ms = 7500 bps), DOWN = 10m (600,000 ms), UNKNOWN = 5m (300,000 ms).
            var commitment  = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("nonce-42:RFID-ABCD")));
            var reservation = new POIStatusReservation("RES-77",
                                                       t0.AddMinutes(40),
                                                       EMobilityProvider_Id.Parse("DE-EMP"),
                                                       commitment);

            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s0, out _, Status: "available",  AdminStatus: "operational", At: t0), Is.True);
            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s1, out _, Status: "reserved",   AdminStatus: "operational", Reservation: reservation, At: t0.AddMinutes(25), ValidUntil: t0.AddMinutes(40)), Is.True);
            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s2, out _, Status: "outOfOrder", AdminStatus: "operational", At: t0.AddMinutes(40), ValidUntil: t0.AddMinutes(50)), Is.True);
            Assert.That(history.TryStateStatus(nameof(EVSE), E11Text, out var s3, out _, Status: "charging",   AdminStatus: "operational", At: t0.AddMinutes(55)), Is.True);

            Assert.That(history.TryMakeCheckpoint(out var cp, out var cpErr, CreatedAt: t0.AddMinutes(58)), Is.True, cpErr);

            var (wPriv, wPub)  = TestParties.Key(new POIPartyId(nameof(RoamingNetworkWitness), "afir-witness-1"), POIKeyKind.Signing);
            using var journal2 = new RoamingNetworkWitnessJournal();
            var witness        = new RoamingNetworkWitness(new RoamingNetworkCommitSigner(wPriv, wPub.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.Witness, "afir-witness-1"),
                                                           journal2);
            Assert.That(history.TryWitness(cp!.Id, witness, out cp, out _, out var wErr, t0.AddMinutes(59)), Is.True, wErr);

            Assert.That(history.TryGetChargingStationProof(S1, out var proof, out var proofErr), Is.True, proofErr);
            Assert.That(VerifiedChargingStation.TryVerify(trustAnchor, proof!, out var verifiedStation, out var vsErr, EVSEId: E11Text, At: Timestamp.Now), Is.True, vsErr);

            // 1. Point-in-time check during the reservation at t0 + 30m:
            Assert.That(verifiedStation!.TryVerifyStatusStatements([ s0!, s1!, s2!, s3! ],
                                                                   out var statusesAt30,
                                                                   out var statusErr,
                                                                   At: t0.AddMinutes(30)),
                        Is.True,
                        statusErr);
            Assert.That(statusesAt30!.TryGetValue($"EVSE:{E11Text}", out var activeAt30), Is.True);
            Assert.That(activeAt30!.Statement.Status,                       Is.EqualTo("reserved"));
            Assert.That(activeAt30.Statement.Reservation?.ReservationId,    Is.EqualTo("RES-77"));
            Assert.That(activeAt30.Statement.Reservation?.HolderCommitment, Is.EqualTo(commitment));

            // Point-in-time check inside the uncovered gap at t0 + 52m -> no active statement!
            Assert.That(verifiedStation.TryVerifyStatusStatements([ s0!, s1!, s2!, s3! ],
                                                                  out var statusesAt52,
                                                                  out _,
                                                                  At: t0.AddMinutes(52)),
                        Is.True);
            Assert.That(statusesAt52!.ContainsKey($"EVSE:{E11Text}"), Is.False);

            // 2. Windowed AFIR availability check with checkpoint + witness quorum:
            var verifiedCp = cp!;
            var proofs = new[] { s0!, s1!, s2!, s3! }.Select(s => {
                Assert.That(history.TryGetStatusStatementProof(verifiedCp.Id, s.Digest, out var p, out _), Is.True);
                return p!;
            }).ToArray();

            var trustedWitness = new TrustedWitness("afir-witness-1", wPub);

            Assert.That(VerifiedStatusAvailability.TryVerify(verifiedStation,
                                                             nameof(EVSE),
                                                             E11Text,
                                                             t0,
                                                             t0.AddHours(1),
                                                             [ s0!, s1!, s2!, s3! ],
                                                             out var availability,
                                                             out var availErr,
                                                             Checkpoints: [ verifiedCp ],
                                                             Proofs:      proofs,
                                                             Policy:      new StatusAvailabilityPolicy(
                                                                              MinimumAvailabilityBasisPoints: 7500,
                                                                              RequireCompleteCoverage:        false,
                                                                              RequireCheckpoints:             true,
                                                                              Witnesses:                      [ trustedWitness ],
                                                                              RequiredWitnesses:              1)),
                        Is.True,
                        availErr);

            Assert.That(availability!.TotalMs,                  Is.EqualTo(3_600_000L));
            Assert.That(availability.UpMs,                      Is.EqualTo(2_700_000L));
            Assert.That(availability.DownMs,                    Is.EqualTo(600_000L));
            Assert.That(availability.UnknownMs,                 Is.EqualTo(300_000L));
            Assert.That(availability.AvailabilityBasisPoints,   Is.EqualTo(7500));
            Assert.That(availability.MeetsTarget,               Is.True);
            Assert.That(availability.Timeline,                  Has.Length.EqualTo(5));
            Assert.That(availability.WitnessedBy,               Is.EquivalentTo(new[] { "afir-witness-1" }));

            // When RequireCompleteCoverage is true, the 5m unknown gap makes MeetsTarget false!
            Assert.That(VerifiedStatusAvailability.TryVerify(verifiedStation,
                                                             nameof(EVSE),
                                                             E11Text,
                                                             t0,
                                                             t0.AddHours(1),
                                                             [ s0!, s1!, s2!, s3! ],
                                                             out var strictCoverage,
                                                             out _,
                                                             Policy: new StatusAvailabilityPolicy(
                                                                         MinimumAvailabilityBasisPoints: 7500,
                                                                         RequireCompleteCoverage:        true)),
                        Is.True);
            Assert.That(strictCoverage!.MeetsTarget, Is.False);

            // Missing sequence in the middle (omitting s2 "outOfOrder") is refused!
            Assert.That(VerifiedStatusAvailability.TryVerify(verifiedStation,
                                                             nameof(EVSE),
                                                             E11Text,
                                                             t0,
                                                             t0.AddHours(1),
                                                             [ s0!, s1!, s3! ],
                                                             out _,
                                                             out var gapErr),
                        Is.False);
            Assert.That(gapErr, Does.Contain("gap"));

        }


        [Test]
        public async Task HTTPAndPeerSync_PropagateStatusStatementsAndCheckpointProofs()
        {

            var leader   = NewAttestedHistory(t0.AddHours(1), out var trustAnchor, out var rnoSigner, EnableStatusSigner: true);
            var follower = RoamingNetworkHistory.Start(StationProofTests.NewNetwork());

            await using var httpServer = new HTTPServer(
                                             IPAddress: IPv4Address.Localhost,
                                             TCPPort:   IPPort.Zero,
                                             AutoStart: true
                                         );
            await using var api = new POI_API(httpServer) {
                AuthorizeCheckpointPush   = (_, _) => true,
                VerifyCheckpointSignature = (cp, sig) => sig.KeyId == rnoSigner.KeyId && cp.VerifySignature(sig, rnoSigner.PublicKey.Key, rnoSigner.KeyId, out _)
            };

            api.AddRoamingNetworkHistory(leader);

            var actualPort = httpServer.TCPPort;
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{actualPort}") };

            Assert.That(leader.TryStateStatus(nameof(EVSE), E11Text, out var s0, out _, Status: "available", AdminStatus: "operational", At: t0), Is.True);
            Assert.That(leader.TryMakeCheckpoint(out var cp, out _, CreatedAt: t0.AddMinutes(5)), Is.True);

            // HTTP GET station statusStatements + checkpoint statusStatement proof
            var stationResp = POIJSON.Read(await http.GetStringAsync($"/RNs/rn1/EVSEs/{Uri.EscapeDataString(E11Text)}/statusStatements")) as JObject;
            Assert.That((stationResp?["statusStatements"] as JArray)?.Count, Is.EqualTo(1));

            var proofResp   = POIJSON.Read(await http.GetStringAsync($"/RNs/rn1/history/checkpoints/{cp!.Id}/statusStatements/{s0!.Digest}/proof")) as JObject;
            Assert.That(RoamingNetworkStatusStatementProof.TryParse(proofResp!, out var httpProof, out var hpErr), Is.True, hpErr);
            Assert.That(httpProof!.Verify(cp, out _), Is.True);

            // Peer sync pulls both current statusStatements and checkpoint statusStatements
            await using var peer = new RoamingNetworkPeer(
                                       new Uri($"ws://127.0.0.1:{actualPort}/RNs/rn1/history/ws"),
                                       follower,
                                       new RoamingNetworkPeerOptions {
                                           TrustAnchor               = trustAnchor,
                                           JoinFromCheckpoint        = false,
                                           FollowCheckpoints         = true,
                                           FollowStatusStatements    = true,
                                           PushCommits               = false,
                                           PushStatus                = false,
                                           PushCheckpoints           = false,
                                           PushPriceStatements       = false,
                                           PushStatusStatements      = false,
                                           VerifyCheckpointSignature = (c, sig) => sig.KeyId == rnoSigner.KeyId && c.VerifySignature(sig, rnoSigner.PublicKey.Key, rnoSigner.KeyId, out _)
                                       });

            await peer.StartAsync();

            Assert.That(follower.TryGetStatusStatement(nameof(EVSE), E11Text, out var synced), Is.True);
            Assert.That(synced!.Digest, Is.EqualTo(s0.Digest));
            Assert.That(follower.TryGetStatusStatementProof(cp.Id, s0.Digest, out var syncedProof, out _), Is.True);
            Assert.That(syncedProof!.Verify(cp, out _), Is.True);

        }

    }

}

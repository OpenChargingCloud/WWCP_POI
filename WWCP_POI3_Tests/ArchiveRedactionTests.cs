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

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.WWCP.POI.tests.Proofs;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.History
{

    /// <summary>
    /// What is erased from a segment of an archive, and how what is left is verified (SPECIFICATION.md, section 10.6):
    /// an entity goes with all below it, from the base, from the commits and from the archived statements.
    /// </summary>
    [TestFixture]
    public class ArchiveRedactionTests
    {

        #region Data

        private static readonly ChargingStationOperator_Id GEF = ChargingStationOperator_Id.Parse("DE*GEF");

        private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.AddHours(-1).ToUnixTimeSeconds());

        // The commits of the segment, in their order.
        private const Int32 EVSEOfS1        = 0;
        private const Int32 S2              = 1;
        private const Int32 S4Added         = 2;
        private const Int32 S4              = 3;
        private const Int32 S5AddedAndS3    = 4;
        private const Int32 S5              = 5;
        private const Int32 S3              = 6;

        private static readonly Lazy<(JObject Segment, RoamingNetworkCheckpoint Checkpoint)> archived = new (NewSegment);

        private static JObject Segment
            => (JObject) archived.Value.Segment.DeepClone();

        private static RoamingNetworkCheckpoint Checkpoint
            => archived.Value.Checkpoint;

        #endregion

        #region (private static) NewSegment()

        /// <summary>
        /// A segment of seven commits up to a checkpoint: changes of an EVSE of the charging station S1, of its sibling S2,
        /// of the stations S4 and S5 an earlier commit added to the same charging pool P1, and of S3 in the pool P2; and
        /// the archived statements of the checkpoint: the status of EVSEs of S1 and S2 and of S3, the prices of an EVSE of S1
        /// and of one of S2.
        /// </summary>
        private static (JObject, RoamingNetworkCheckpoint) NewSegment()
        {

            var archive  = new RoamingNetworkHistoryMemoryArchive();
            var history  = RoamingNetworkHistory.Start(StationProofTests.NewNetwork(),
                                                       Store:      new RoamingNetworkHistoryMemoryStore(),
                                                       Retention:  new () { VersionCheckpointInterval = 1, RecentVersions = 100, RetainCommits = 1, CompactAfterLogEntries = Int64.MaxValue },
                                                       Archive:    archive);

            history.CheckpointSigners       = [ CheckpointTests.RNOSigner ];
            history.PriceStatementSigners   = [ PriceStatementTests.Signer(GEF) ];
            history.StatusStatementSigners  = [ PriceStatementTests.Signer(GEF) ];
            history.CompactsTo              = _ => true;

            void Commit(params RoamingNetworkChange[] Changes)
            {
                var result = history.Commit(history.Head.RoamingNetwork.CreateSignedChangeSet(Changes, CreatedAt: T0.AddMinutes((Double) history.Head.Commit.Revision)));
                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);
            }

            static RoamingNetworkChange Change(String Type, String Id, JToken Value)
                => RoamingNetworkChange.UpdateProperty(Type, Id, Type == nameof(EVSE) ? "maxPower" : "dataSource", null, Value);

            static RoamingNetworkChange AddedToP1(String Id)
                => RoamingNetworkChange.Add(nameof(ChargingStation), Id, new JObject(new JProperty("@id", Id)), nameof(ChargingPool), "DE*GEF*P1");

            Commit(Change(nameof(EVSE),            "DE*GEF*E1*2", 11000));
            Commit(Change(nameof(ChargingStation), "DE*GEF*S2",   "Jane Doe"));
            Commit(AddedToP1("DE*GEF*S4"));
            Commit(Change(nameof(ChargingStation), "DE*GEF*S4",   "Jane Doe"));
            Commit(AddedToP1("DE*GEF*S5"), Change(nameof(ChargingStation), "DE*GEF*S3", "s3"));
            Commit(Change(nameof(ChargingStation), "DE*GEF*S5",   "Jane Doe"));
            Commit(Change(nameof(ChargingStation), "DE*GEF*S3",   "s3 again"));

            var prices = """{"prices":[{"chargingTariffId":"DE*GEF*T1","elements":[{"priceComponents":[{"type":"ENERGY","price":0.42,"stepSize":1}]}]}]}""";

            foreach (var (kind, type, id, value) in new[] {
                         (POIRuntimeStatusKind.Status,      nameof(EVSE),            "DE*GEF*E1*2", "charging"),
                         (POIRuntimeStatusKind.Status,      nameof(EVSE),            "DE*GEF*E2*1", "charging"),
                         (POIRuntimeStatusKind.Status,      nameof(ChargingStation), "DE*GEF*S3",   "outOfService"),
                         (POIRuntimeStatusKind.PriceStatus, nameof(EVSE),            "DE*GEF*E1*2", prices),
                         (POIRuntimeStatusKind.PriceStatus, nameof(EVSE),            "DE*GEF*E2*1", prices) })
            {
                Assert.That(history.RuntimeStatus.TryUpdate(kind, type, id, value, T0.AddMinutes(20), out _, out var statusError),
                            Is.EqualTo(POIStatusUpdateResult.Updated), statusError);
            }

            var now = Timestamp.Now.AddSeconds(1);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError, CreatedAt: now),  Is.True, checkpointError);

            Commit(RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "after"));
            Commit(RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "after that"));

            Assert.That(history.Compact(out var compactError),                                                   Is.True, compactError);

            return (archive.Load(1)!.ToJSON(), checkpoint!);

        }

        #endregion

        #region (private static) Erased(Segment, Targets) / RedactedCommits(Segment) / Digests(Segment, Statements) / Verify(...)

        private static JObject Erased(JObject                               Segment,
                                      params (String Type, String Id)[]     Targets)
        {
            Assert.That(ArchiveSegmentRedactor.TryRedact(Segment, [ .. Targets.Select(target => new ArchiveRedactionTarget(target.Type, target.Id)) ], T0.AddMinutes(30), "Art. 17", out var redacted, out var error), Is.True, error);
            return redacted!;
        }

        private static Int32[] RedactedCommits(JObject Segment)
            => [ .. Segment["commits"]!.Select((commit, index) => (commit, index)).Where(item => item.commit["redacted"] is not null).Select(item => item.index) ];

        private static JArray StatusStatements(JObject Segment)
            => (JArray) Segment["checkpointStatusStatements"]![0]!["statusStatements"]!;

        private static JArray PriceStatements(JObject Segment)
            => (JArray) Segment["checkpointPriceStatements"]![0]!["priceStatements"]!;

        /// <summary>
        /// Whether the statements of a batch are erased, in the order of the batch.
        /// </summary>
        private static Boolean[] AreErased(JArray Statements)
            => [ .. Statements.Select(statement => statement["redacted"] is not null) ];

        private static String? Verify(JObject                             Segment,
                                      params RoamingNetworkCheckpoint[]   Checkpoints)
            => ArchiveSegmentRedactor.TryVerify(Segment, Checkpoints.Length == 0 ? [ Checkpoint ] : Checkpoints, out _, out var error) ? null : error ?? "";

        private static String? VerifyChanged(JObject          Segment,
                                             Action<JObject>  Change)
        {
            var changed = (JObject) Segment.DeepClone();
            Change(changed);
            return Verify(changed);
        }

        #endregion


        #region Erasing_a_charging_pool_erases_all_below_it()

        /// <summary>
        /// Also what a commit names without the pool, and what an earlier commit of the segment added to it.
        /// </summary>
        [Test]
        public void Erasing_a_charging_pool_erases_all_below_it()
        {

            var redacted = Erased(Segment, (nameof(ChargingPool), "DE*GEF*P1"));
            var text     = CanonicalJSON.Serialize(redacted);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Verify(Segment),                                         Is.Null);
                Assert.That(Verify(redacted),                                        Is.Null);
                Assert.That(RedactedCommits(redacted),                               Is.EqualTo(new[] { EVSEOfS1, S2, S4Added, S4, S5AddedAndS3, S5 }));

                foreach (var erased in new[] { "DE*GEF*S1", "DE*GEF*S2", "DE*GEF*S4", "DE*GEF*S5", "DE*GEF*E1", "DE*GEF*E2", "Jane Doe" })
                    Assert.That(text,                                                Does.Not.Contain(erased));

                Assert.That(text,                                                    Does.Contain("DE*GEF*S3"));

                // The marker names what was asked for.
                foreach (var commit in redacted["commits"]!.Where(commit => commit["redacted"] is not null))
                    Assert.That(commit["redacted"]!["entities"]!.ToString(Newtonsoft.Json.Formatting.None),
                                                                                     Is.EqualTo("""[{"entityType":"ChargingPool","entityId":"DE*GEF*P1"}]"""));

                Assert.That(AreErased(StatusStatements(redacted)),                   Is.EqualTo(new[] { false, true, true }));
                Assert.That(StatusStatements(redacted)[0]["entityId"]!.Value<String>(),  Is.EqualTo("DE*GEF*S3"));
                Assert.That(AreErased(PriceStatements(redacted)),                    Is.EqualTo(new[] { true, true }));

                Assert.That(ArchiveSegmentRedactor.TryVerify(redacted, [ Checkpoint ], out var verified, out _), Is.True);
                Assert.That(verified?.ArchivedStatusCheckpointCount,                 Is.EqualTo(1));
                Assert.That(verified?.RedactedCommitIds.Length,                      Is.EqualTo(6));

            }

        }

        #endregion

        #region Erasing_a_charging_station_leaves_its_siblings()

        [Test]
        public void Erasing_a_charging_station_leaves_its_siblings()
        {

            var redacted = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S1"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Verify(redacted),                       Is.Null);
                Assert.That(RedactedCommits(redacted),              Is.EqualTo(new[] { EVSEOfS1 }));
                Assert.That(AreErased(StatusStatements(redacted)),  Is.EqualTo(new[] { false, true, false }));
                Assert.That(AreErased(PriceStatements(redacted)),   Is.EqualTo(new[] { true, false }));
            }

        }

        #endregion

        #region Erasing_an_operator_leaves_nothing_of_it(OperatorId)

        /// <summary>
        /// Named as its identification type reads it, not only as the network writes it.
        /// </summary>
        [TestCase("DE*GEF")]
        [TestCase("de*gef")]
        public void Erasing_an_operator_leaves_nothing_of_it(String OperatorId)
        {

            var redacted = Erased(Segment, (nameof(ChargingStationOperator), OperatorId));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Verify(redacted),                                                        Is.Null);
                Assert.That(RedactedCommits(redacted),                                               Is.EqualTo(Enumerable.Range(0, 7)));
                Assert.That(CanonicalJSON.Serialize(redacted).Replace("DE*GEF\"", "").Contains("DE*GEF"),  Is.False, "Only the marker names it.");
                Assert.That(AreErased(StatusStatements(redacted)),                                   Is.All.True);
            }

        }

        #endregion

        #region Erasing_again_prunes_the_base_further()

        /// <summary>
        /// The base of a segment redacted once is pruned already: what is erased next goes from it as well, whether it is
        /// given completely there or partially, and its root stays the effective tree of its commit.
        /// </summary>
        [Test]
        public void Erasing_again_prunes_the_base_further()
        {

            static JToken Stations(JObject Segment, String Pool)
                => Segment["base"]!["prunedRoamingNetwork"]!.SelectTokens($"$..['@id']").
                                                             Single(id => id.Value<String>() == Pool).Parent!.Parent!["chargingStations"]!;

            static String BaseOf(JObject Segment)
                => CanonicalJSON.Serialize(Segment["base"]!);

            var first      = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S2"));
            var station    = Erased(first,   (nameof(ChargingStation), "DE*GEF*S1"));
            var evse       = Erased(first,   (nameof(EVSE),            "DE*GEF*E1*2"));
            var pool       = Erased(first,   (nameof(ChargingPool),    "DE*GEF*P1"));
            var otherPool  = Erased(first,   (nameof(ChargingStation), "DE*GEF*S3"));
            var all        = Erased(first,   (nameof(ChargingStationOperator), "DE*GEF"));

            using (Assert.EnterMultipleScope())
            {

                foreach (var segment in new[] { first, station, evse, pool, otherPool, all })
                    Assert.That(Verify(segment),                                 Is.Null);

                Assert.That(BaseOf(first),                                       Does.Contain("DE*GEF*S1").And.Contain("DE*GEF*E1*2"));

                // Nothing is left of the stations of P1: their array is its root and size.
                Assert.That(BaseOf(station),                                     Does.Not.Contain("DE*GEF*S1").And.Not.Contain("DE*GEF*E1").And.Contain("DE*GEF*S3"));
                Assert.That(((JObject) Stations(station, "DE*GEF*P1")).Properties().Select(property => property.Name),  Is.EquivalentTo(new[] { "@merkleRoot", "@size" }));

                // Below what stays.
                Assert.That(BaseOf(evse),                                        Does.Not.Contain("DE*GEF*E1*2").And.Contain("DE*GEF*S1"));
                Assert.That(Stations(evse, "DE*GEF*P1")["@leaves"]!.Count(),     Is.EqualTo(1));

                // What is still complete becomes partial.
                Assert.That(BaseOf(pool),                                        Does.Not.Contain("DE*GEF*P1").And.Not.Contain("DE*GEF*S1").And.Contain("DE*GEF*S3"));
                Assert.That(BaseOf(otherPool),                                   Does.Not.Contain("DE*GEF*S3").And.Contain("DE*GEF*S1"));
                Assert.That(BaseOf(all),                                         Does.Not.Contain("DE*GEF"));

                // In one go or one after the other: the same base.
                Assert.That(BaseOf(station),                                     Is.EqualTo(BaseOf(Erased(Segment, (nameof(ChargingStation), "DE*GEF*S1"), (nameof(ChargingStation), "DE*GEF*S2")))));
                Assert.That(BaseOf(evse),                                        Is.EqualTo(BaseOf(Erased(Segment, (nameof(EVSE), "DE*GEF*E1*2"),          (nameof(ChargingStation), "DE*GEF*S2")))));

                // The same again, and what it does not hold.
                foreach (var target in new[] { "DE*GEF*S2", "DE*GEF*S9" })
                    Assert.That(CanonicalJSON.Serialize(Erased(first, (nameof(ChargingStation), target))),  Is.EqualTo(CanonicalJSON.Serialize(first)), target);

                // The hash algorithm left out is the one of the commit.
                var leftOut = (JObject) first.DeepClone();
                ((JObject) leftOut["base"]!).Remove("hashAlgorithm");
                Assert.That(Verify(Erased(leftOut, (nameof(ChargingStation), "DE*GEF*S1"))),  Is.Null);

            }

        }

        #endregion

        #region What_can_not_be_erased_is_refused()

        /// <summary>
        /// Never a segment given back as redacted that still holds what was to be erased.
        /// </summary>
        [Test]
        public void What_can_not_be_erased_is_refused()
        {

            static String? Refusal(JObject Segment, String Type, String Id)
                => ArchiveSegmentRedactor.TryRedact(Segment, [ new ArchiveRedactionTarget(nameof(ChargingStation), "DE*GEF*S1"), new ArchiveRedactionTarget(Type, Id) ], T0, null, out var redacted, out var error)
                       ? null
                       : redacted is null ? error : "It gives a segment as well!";

            static JObject Changed(JObject Segment, Action<JObject> Change)
            {
                Change((JObject) Segment["base"]!);
                return Segment;
            }

            var redacted = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S2"));
            var network  = Segment["base"]!["roamingNetwork"]!["@id"]!.Value<String>()!;

            using (Assert.EnterMultipleScope())
            {

                foreach (var segment in new[] { Segment, redacted })
                {
                    Assert.That(Refusal(segment, nameof(RoamingNetwork),         network),   Is.EqualTo($"The RoamingNetwork '{network}' can not be erased from an archive segment, as its base is verified with it!"));
                    Assert.That(Refusal(segment, nameof(RoamingNetworkOperator), "DE*RNO"),  Is.EqualTo("The RoamingNetworkOperator 'DE*RNO' can not be erased from an archive segment, as its base is verified with it!"));
                    Assert.That(Refusal(segment, nameof(ChargingPool),           "DE*GEF*P2"),  Is.Null);
                }

                Assert.That(Refusal(Changed(Segment,                        json => json["comment"] = "Jane Doe"),              nameof(ChargingPool), "DE*GEF*P2"),  Is.EqualTo("An archive segment base must not name the property 'comment'!"));
                Assert.That(Refusal(Changed((JObject) redacted.DeepClone(), json => json["hashAlgorithm"] = 256),               nameof(ChargingPool), "DE*GEF*P2"),  Is.EqualTo("Redacted archive segment base requires a valid 'hashAlgorithm'!"));
                Assert.That(Refusal(Changed((JObject) redacted.DeepClone(), json => json["prunedRoamingNetwork"]!["chargingStationOperators"] = 1),  nameof(ChargingPool), "DE*GEF*P2"),
                                                                                                                                Is.EqualTo("roamingNetwork.chargingStationOperators must be an array of its children, pruned or partial!"));

            }

        }

        #endregion

        #region Erasing_what_the_segment_does_not_hold_leaves_it_as_it_is()

        [Test]
        public void Erasing_what_the_segment_does_not_hold_leaves_it_as_it_is()
        {

            foreach (var target in new[] { (nameof(ChargingStation),         "DE*GEF*S9"),
                                           (nameof(ChargingPool),            "DE*GEF*P9"),
                                           (nameof(ChargingStationOperator), "DE*ABC") })
                Assert.That(CanonicalJSON.Serialize(Erased(Segment, target)),  Is.EqualTo(CanonicalJSON.Serialize(Segment)), target.Item2);

        }

        #endregion

        #region What_lost_its_place_is_taken_as_below_what_can_embed_it()

        /// <summary>
        /// The commit adding the station S5 to the pool P1 is redacted already, as it changed S3 as well: nothing says any
        /// more what embeds S5, so it goes with every pool of its operator, not with one of another.
        /// </summary>
        [Test]
        public void What_lost_its_place_is_taken_as_below_what_can_embed_it()
        {

            var first = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S3"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RedactedCommits(first),                                                    Is.EqualTo(new[] { S5AddedAndS3, S3 }));
                Assert.That(RedactedCommits(Erased(first, (nameof(ChargingPool), "DE*GEF*P1"))),       Is.EqualTo(new[] { EVSEOfS1, S2, S4Added, S4, S5AddedAndS3, S5, S3 }));
                Assert.That(RedactedCommits(Erased(first, (nameof(ChargingPool), "DE*GEF*P2"))),       Is.EqualTo(new[] { S5AddedAndS3, S5, S3 }));
                Assert.That(RedactedCommits(Erased(first, (nameof(ChargingPool), "DE*XYZ*P1"))),       Is.EqualTo(new[] { S5AddedAndS3, S3 }));
            }

        }

        #endregion

        #region The_last_changes_of_what_is_erased_go_with_it()

        [Test]
        public void The_last_changes_of_what_is_erased_go_with_it()
        {

            static JObject LastChange(String Type, String Id)
                => new (new JProperty("entityType", Type), new JProperty("entityId", Id), new JProperty("lastChange", "2026-10-19T12:00:00.000Z"));

            var segment = Segment;
            segment["base"]!["effectiveLastChanges"] = new JArray(LastChange(nameof(ChargingStation), "DE*GEF*S3"), LastChange(nameof(EVSE), "DE*GEF*E1*2"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Erased(segment, (nameof(ChargingPool),            "DE*GEF*P1"))["base"]!["effectiveLastChanges"]!.Single()["entityId"]!.Value<String>(),  Is.EqualTo("DE*GEF*S3"));
                Assert.That(Erased(segment, (nameof(ChargingStationOperator), "DE*GEF"))   ["base"]!["effectiveLastChanges"],                                       Is.Null);
            }

        }

        #endregion


        #region A_batch_with_an_erased_statement_is_verified_as_written()

        /// <summary>
        /// The digest of an erased statement stays at its place, so that its checkpoint proves the others of the batch.
        /// </summary>
        [Test]
        public void A_batch_with_an_erased_statement_is_verified_as_written()
        {

            var redacted  = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S1"));
            var other     = Checkpoint.CommitId.ToString();
            var erased    = 1;

            static void Swap(JArray Statements, Int32 First, Int32 Second)
            {
                var (first, second)  = (Statements[First].DeepClone(), Statements[Second].DeepClone());
                Statements[First]    = second;
                Statements[Second]   = first;
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Verify(redacted),  Is.Null);
                Assert.That(((JObject) StatusStatements(redacted)[erased]).Properties().Select(property => property.Name),  Is.EqualTo(new[] { "digest", "redacted" }));

                // Of a batch without an erased one the order does not matter, as it can be calculated.
                Assert.That(VerifyChanged(Segment,  segment => Swap(StatusStatements(segment), 0, 2)),                       Is.Null);
                Assert.That(VerifyChanged(redacted, segment => Swap(StatusStatements(segment), 0, 2)),                       Does.Contain("are not in the order of its tree!"));
                Assert.That(VerifyChanged(redacted, segment => Swap(StatusStatements(segment), 0, 1)),                       Does.Contain("Archived statusStatements root mismatch for checkpoint"));

                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["digest"] = other),         Does.Contain("Archived statusStatements root mismatch for checkpoint"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment).RemoveAt(erased)),                  Does.Contain("Archived statusStatements root mismatch for checkpoint"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment).Add(StatusStatements(segment)[erased].DeepClone())),
                                                                                                                             Does.Contain("name a statement twice!"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["digest"] = other.ToUpperInvariant()),
                                                                                                                             Is.EqualTo("The digest of an erased status statement must be 64 lowercase hexadecimal digits!"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["digest"] = 1),             Is.EqualTo("The digest of an erased status statement must be 64 lowercase hexadecimal digits!"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["entityId"] = "DE*GEF*S1"), Is.EqualTo("An erased status statement must not name the property 'entityId'!"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["redacted"] = "yes"),       Is.EqualTo("The redaction marker of an erased status statement must be a JSON object!"));
                Assert.That(VerifyChanged(redacted, segment => StatusStatements(segment)[erased]["redacted"]!["by"] = "me"), Is.EqualTo("A statement redaction marker must not name the property 'by'!"));

                // Without its checkpoint an erased one is no more than a claim.
                Assert.That(VerifyChanged(Segment,  segment => segment["checkpointStatusStatements"]![0]!["checkpointId"] = other),   Is.Null);
                Assert.That(VerifyChanged(redacted, segment => segment["checkpointStatusStatements"]![0]!["checkpointId"] = other),   Is.EqualTo("Every erased status statement in an archive segment must be proven by the root of its checkpoint!"));

            }

        }

        #endregion

        #region Erasing_more_statements_keeps_those_erased_before()

        [Test]
        public void Erasing_more_statements_keeps_those_erased_before()
        {

            var first   = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S1"));
            var second  = Erased(first,   (nameof(ChargingStation), "DE*GEF*S2"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(AreErased(StatusStatements(second)),             Is.EqualTo(new[] { false, true, true }));
                Assert.That(JToken.DeepEquals(StatusStatements(second)[1], StatusStatements(first)[1]),  Is.True);
                Assert.That(Verify(second),                                  Is.Null);
            }

        }

        #endregion


        #region A_segment_is_read_as_10_6_writes_it()

        [Test]
        public void A_segment_is_read_as_10_6_writes_it()
        {

            var redacted  = Erased(Segment, (nameof(ChargingStation), "DE*GEF*S1"));
            var commit    = redacted["commits"]![EVSEOfS1]!;
            var commitId  = commit["@id"]!.Value<String>();

            JObject Commit(JObject Segment)
                => (JObject) Segment["commits"]![EVSEOfS1]!;

            using (Assert.EnterMultipleScope())
            {

                // The information.
                Assert.That(VerifyChanged(Segment,  segment => segment["info"]!["number"]     = 7),                                  Is.Null);
                Assert.That(VerifyChanged(Segment,  segment => segment["info"]!["number"]     = 0),                                  Is.EqualTo("The number of an archive segment must be a whole number, beginning with 1!"));
                Assert.That(VerifyChanged(Segment,  segment => segment["info"]!["size"]       = 8),                                  Is.EqualTo("The size of the archive segment 1 must be the number of its commitIds, 7!"));
                Assert.That(VerifyChanged(Segment,  segment => ((JObject) segment["info"]!).Remove("size")),                         Is.EqualTo("The size of the archive segment 1 must be the number of its commitIds, 7!"));
                Assert.That(VerifyChanged(Segment,  segment => segment["info"]!["archivedAt"] = "2026-10-20T12:06:00Z"),             Is.EqualTo("The timestamp 'archivedAt' of an archive segment must be in UTC and with milliseconds!"));

                // The base names nothing but what a snapshot holds.
                Assert.That(VerifyChanged(Segment,  segment => segment["base"]!["comment"]      = "Jane Doe"),                       Is.EqualTo("An archive segment base must not name the property 'comment'!"));
                Assert.That(VerifyChanged(redacted, segment => segment["base"]!["comment"]      = "Jane Doe"),                       Is.EqualTo("An archive segment base must not name the property 'comment'!"));

                // The hash algorithm of a pruned base: left out, that of the commit; null is not left out.
                Assert.That(VerifyChanged(redacted, segment => ((JObject) segment["base"]!).Remove("hashAlgorithm")),                Is.Null);
                Assert.That(VerifyChanged(redacted, segment => segment["base"]!["hashAlgorithm"] = JValue.CreateNull()),             Is.EqualTo("Redacted archive segment base requires a valid 'hashAlgorithm'!"));
                Assert.That(VerifyChanged(redacted, segment => segment["base"]!["hashAlgorithm"] = new JObject()),                   Is.EqualTo("Redacted archive segment base requires a valid 'hashAlgorithm'!"));

                // A redacted commit.
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["@context"] = RoamingNetworkCommit.JSONLDContext),    Is.Null);
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["@context"] = RoamingNetworkCommit.JSONLDContext + "1"),  Is.EqualTo("Invalid @context on redacted archived commit!"));
                Assert.That(VerifyChanged(redacted, segment => ((JArray) Commit(segment)["parentIds"]!).Add(1)),                     Is.EqualTo($"The parentIds of redacted commit '{commitId}' must be texts!"));
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["@id"] = new JObject()),                              Is.EqualTo($"Invalid redacted commit '{commitId}'!"));
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["revision"] = new JValue(System.Numerics.BigInteger.Pow(10, 30))),  Is.EqualTo($"Invalid redacted commit '{commitId}'!"));
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["redacted"]!["entities"]![0]!["entityId"]   = 1),     Is.EqualTo("The property 'entityId' must be a text!"));
                Assert.That(VerifyChanged(redacted, segment => Commit(segment)["redacted"]!["entities"]![0]!["entityType"] = new JObject()),  Is.EqualTo("The property 'entityType' must be a text!"));

                // The archived statements.
                foreach (var (batches, statements, description) in new[] { ("checkpointPriceStatements",  "priceStatements",  "price statement"),
                                                                           ("checkpointStatusStatements", "statusStatements", "status statement") })
                {
                    Assert.That(VerifyChanged(Segment, segment => ((JArray) segment[batches]!).Add("text")),                         Is.EqualTo($"An archived {statements} entry must be a JSON object!"));
                    Assert.That(VerifyChanged(Segment, segment => segment[batches]![0]!["comment"] = "Jane Doe"),                    Is.EqualTo($"An archived {statements} entry must not name the property 'comment'!"));
                    Assert.That(VerifyChanged(Segment, segment => ((JObject) segment[batches]![0]!).Remove("checkpointId")),         Is.EqualTo("The property 'checkpointId' must be a text!"));
                    Assert.That(VerifyChanged(Segment, segment => ((JArray) segment[batches]![0]![statements]!).Add("text")),        Is.EqualTo($"An archived {description} must be a JSON object!"));
                }

                // A checkpoint given twice.
                Assert.That(Verify(Segment, Checkpoint, Checkpoint),                                                                 Is.EqualTo($"The checkpoint '{Checkpoint.Id}' is given more than once!"));

            }

        }

        #endregion

        #region The_hash_algorithm_left_out_of_a_pruned_base_is_the_one_of_its_commit()

        [Test]
        public void The_hash_algorithm_left_out_of_a_pruned_base_is_the_one_of_its_commit()
        {

            var json      = StationProofTests.NewNetwork().ToJSON(IncludeETags: false);
            json["treeHashAlgorithms"] = new JArray("sha384");

            Assert.That(RoamingNetwork.TryParse(json, out var network, out var networkError),  Is.True, networkError);

            var archive   = new RoamingNetworkHistoryMemoryArchive();
            var history   = RoamingNetworkHistory.Start(network!,
                                                        Store:      new RoamingNetworkHistoryMemoryStore(),
                                                        Retention:  new () { VersionCheckpointInterval = 1, RecentVersions = 100, RetainCommits = 1, CompactAfterLogEntries = Int64.MaxValue },
                                                        Archive:    archive);

            history.CheckpointSigners  = [ CheckpointTests.RNOSigner ];
            history.CompactsTo         = _ => true;

            foreach (var value in new[] { "v1", "v2", "v3" })
            {

                var result = history.Commit(history.Head.RoamingNetwork.CreateSignedChangeSet([ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, value) ],
                                                                                              CreatedAt: T0.AddMinutes((Double) history.Head.Commit.Revision)));
                Assert.That(result.Status,                                                     Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

                if (value == "v1")
                    Assert.That(history.TryMakeCheckpoint(out _, out var checkpointError, CreatedAt: T0.AddMinutes(1)),  Is.True, checkpointError);

            }

            Assert.That(history.Compact(out var compactError),                                 Is.True, compactError);

            var redacted  = Erased(archive.Load(1)!.ToJSON(), (nameof(ChargingStation), "DE*GEF*S1"));
            var @base     = (JObject) redacted["base"]!;

            Assert.That(@base["hashAlgorithm"]!.Value<String>(),                               Is.EqualTo("sha384"));
            @base.Remove("hashAlgorithm");
            Assert.That(ArchiveSegmentRedactor.TryVerify(redacted, [ .. history.Checkpoints ], out var verified, out var error),  Is.True, error);
            Assert.That(verified!.BaseRedacted,                                                Is.True);

        }

        #endregion


        #region A_proof_of_absence_is_checked_as_14_12_says()

        [Test]
        public void A_proof_of_absence_is_checked_as_14_12_says()
        {

            var network  = StationProofTests.NewNetwork();
            var tree     = network.EffectiveTree(ETagHashAlgorithm.SHA256);

            static AbsencePathStep[] Path(String Pool, String Station)
                => [ new ("chargingStationOperators", "DE*GEF"), new ("chargingPools", Pool), new ("chargingStations", Station) ];

            JObject ProofOf(AbsencePathStep[] Steps)
            {
                Assert.That(tree.TryGetAbsenceProof(Steps, "EVSEs", [ "DE*GEF*E9" ], out var proof, out var error),  Is.True, error);
                return proof!.ToJSON();
            }

            static String? Check(JObject Proof, String NetworkId, AbsencePathStep[] Steps, out VerifiedAbsenceProof? Verified)
            {
                Verified = null;
                Assert.That(RoamingNetworkProof.TryParse(Proof.ToString(), out var proof, out var error),            Is.True, error);
                Assert.That(proof!.TryCalculateETag(out var eTag, out error),                                        Is.True, error);
                return VerifiedAbsenceProof.TryVerifyAgainstETag(NetworkId, eTag, proof, Steps, "EVSEs", [ "DE*GEF*E9" ], out Verified, out error) ? null : error;
            }

            var belowP9  = ProofOf(Path("DE*GEF*P9", "DE*GEF*S9"));
            var ofS3     = ProofOf(Path("DE*GEF*P2", "DE*GEF*S3"));

            using (Assert.EnterMultipleScope())
            {

                // Below an absent ancestor the rest of the path is checked all the same.
                Assert.That(Check(belowP9, network.Id.ToString(), Path("DE*GEF*P9", "DE*GEF*S9"),  out var absent),  Is.Null);
                Assert.That(absent?.AbsentAncestor?.TargetId,                                                        Is.EqualTo("DE*GEF*P9"));
                Assert.That(Check(belowP9, network.Id.ToString(), Path("DE*GEF*P9", "DE*GEF*S9 "), out _),           Is.EqualTo("Invalid absence proof path step!"));

                // A child array left out, and one given completely as an empty array.
                Assert.That(Check(ofS3,    network.Id.ToString(), Path("DE*GEF*P2", "DE*GEF*S3"),  out var none),    Is.Null);
                Assert.That(none?.Resolutions.Single().ProofForm,                                                    Is.EqualTo("empty-array"));

                var given = (JObject) ofS3.DeepClone();
                given.Descendants().OfType<JObject>().Single(entity => entity["@id"]?.ToString() == "DE*GEF*S3")["EVSEs"] = new JArray();
                Assert.That(Check(given,   network.Id.ToString(), Path("DE*GEF*P2", "DE*GEF*S3"),  out var empty),   Is.Null);
                Assert.That(empty?.Resolutions.Single().ProofForm,                                                   Is.EqualTo("complete-array"));

                // The identification of the network is a text.
                foreach (var (id, expected) in new (JToken, String?)[] { ("1", null), (1, "Absence proof roamingNetwork '@id' does not match '1'!") })
                {
                    var named = (JObject) ofS3.DeepClone();
                    named["roamingNetwork"]!["@id"] = id;
                    Assert.That(Check(named, "1", Path("DE*GEF*P2", "DE*GEF*S3"), out _),                            Is.EqualTo(expected));
                }

            }

        }

        #endregion

        #region An_identifier_of_a_publication_has_no_control_characters_and_no_white_space_around_it()

        /// <summary>
        /// SPECIFICATION.md, sections 13.4 and 14.6: what does is refused, not trimmed.
        /// </summary>
        [Test]
        public void An_identifier_of_a_publication_has_no_control_characters_and_no_white_space_around_it()
        {

            static Boolean IsIssuer(String Id)
                => TrustListCuratorAnchor.TryParse(new JObject(
                                                       new JProperty("@context",      TrustListCuratorAnchor.JSONLDContext),
                                                       new JProperty("issuerId",      Id),
                                                       new JProperty("minConsensus",  1),
                                                       new JProperty("holders",       new JArray(new String('a', 64)))
                                                   ), out _, out _);

            static Boolean IsWitness(String Id)
            {
                WitnessPublicationPolicy.TryParse(new JObject(
                                                      new JProperty("@context",               WitnessPublicationPolicy.JSONLDContext),
                                                      new JProperty("requiredOrganizations",  1),
                                                      new JProperty("witnesses",              new JArray(new JObject(
                                                                                                  new JProperty("id",            Id),
                                                                                                  new JProperty("organization",  "Witnesses"),
                                                                                                  new JProperty("role",          "price-publication-and-time"),
                                                                                                  new JProperty("networks",      new JArray())
                                                                                              )))
                                                  ), out _, out var error);
                return error == "Explicit witness network scopes required!";
            }

            using (Assert.EnterMultipleScope())
            {

                foreach (var id in new[] { "W", "witness.example.org", "Prüfstelle Nord", "a\u00A0b", "a\uFEFFb", "a\u200B", new String('w', 512) })
                {
                    Assert.That(IsIssuer (id),  Is.True,  id);
                    Assert.That(IsWitness(id),  Is.True,  id);
                }

                foreach (var id in new[] { "", " ", " W", "W ", "\u00A0W", "W\u2003", "W\u3000", "\uFEFFW", "W\uFEFF",
                                           "a\u0000b", "a\nb", "a\u001Fb", "a\u007Fb", "a\u0085b", "a\u009Fb", "W\u0085", new String('w', 513) })
                {
                    Assert.That(IsIssuer (id),  Is.False, String.Join(" ", id.Take(8).Select(character => ((Int32) character).ToString("X4"))));
                    Assert.That(IsWitness(id),  Is.False, String.Join(" ", id.Take(8).Select(character => ((Int32) character).ToString("X4"))));
                }

            }

        }

        #endregion

    }

}

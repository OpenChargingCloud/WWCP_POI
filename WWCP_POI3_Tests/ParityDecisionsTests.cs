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

using System.Text;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.WWCP.POI.tests.History;
using cloud.charging.open.protocols.WWCP.POI.tests.Proofs;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// Where WWCP_POI3 decides as WWCP_POI.TS since the decisions on 0.8.0 of 2026-12-13: what it refuses, and in which words.
    /// </summary>
    [TestFixture]
    public class ParityDecisionsTests
    {

        #region Data

        private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-10-19T12:00:00Z");

        #endregion

        #region (private static) History()

        /// <summary>
        /// A history of a network with two commits after its genesis, and a checkpoint.
        /// </summary>
        private static RoamingNetworkHistory History()
        {

            var history = RoamingNetworkHistory.Start(new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"),
                                                                         DataSource:  "v0",
                                                                         Created:     DateTimeOffset.Parse("2026-01-01T00:00:00Z")).WithKeys());

            history.CheckpointSigners = [ CheckpointTests.RNOSigner ];

            foreach (var value in new[] { "v1", "v2" })
            {

                var result = history.Commit(history.Head.RoamingNetwork.CreateSignedChangeSet(
                                                [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, value) ],
                                                CreatedAt: T0.AddMinutes((Double) history.Head.Commit.Revision)
                                            ));

                Assert.That(result.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), result.ErrorResponse);

            }

            return history;

        }

        #endregion


        #region D: the words of a parent named twice, and of a checkpoint of no commit

        [Test]
        public void A_commit_naming_a_parent_twice_is_refused_in_words_of_its_own()
        {

            var commit  = History().Head.Commit;
            var json    = commit.ToJSON();

            json[RoamingNetworkCommit.PropertyKeys.ParentIds] = new JArray(commit.ParentIds[0].ToString(), commit.ParentIds[0].ToString());

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingNetworkCommit.TryParse(json, out var parsed, out var error),  Is.False);
                Assert.That(parsed,  Is.Null);
                Assert.That(error,   Is.EqualTo("A commit must not name a parent twice."));
            }

        }

        [Test]
        public void A_checkpoint_of_no_commit_is_refused_in_words_of_its_own()
        {

            var history = History();

            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError, CreatedAt: T0.AddMinutes(10)),  Is.True, checkpointError);

            var json = checkpoint!.ToJSON();
            json[RoamingNetworkCheckpoint.PropertyKeys.Commits]![RoamingNetworkCheckpoint.PropertyKeys.Size] = 0;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingNetworkCheckpoint.TryParse(json, out var parsed, out var error),  Is.False);
                Assert.That(parsed,  Is.Null);
                Assert.That(error,   Is.EqualTo("A checkpoint has at least its own commit."));
            }

        }

        #endregion

        #region P6: revision 0 for a genesis commit, refused when read

        [Test]
        public void A_genesis_commit_of_another_revision_than_0_is_refused_when_read()
        {

            // A genesis of a version of revision 2, identified by its content.
            var history  = History();
            var genesis  = RoamingNetworkCommit.Genesis(history.Head.RoamingNetwork);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(genesis.Revision,  Is.EqualTo(2UL));

                Assert.That(RoamingNetworkCommit.TryParse(genesis.ToJSON(),                                 out var fromJSON, out var jsonError),  Is.False);
                Assert.That(fromJSON,   Is.Null);
                Assert.That(jsonError,  Is.EqualTo("A genesis commit must have revision 0!"));

                Assert.That(RoamingNetworkCommit.TryParse(genesis.ToCBOR(),                                 out _,            out var cborError),  Is.False);
                Assert.That(cborError,  Is.EqualTo("A genesis commit must have revision 0!"));

                // The genesis of a first version is read as ever.
                var start = RoamingNetworkCommit.Genesis(new RoamingNetwork(RoamingNetwork_Id.Parse("rn1"), DataSource: "v0", Created: T0).WithKeys());
                Assert.That(start.Revision,  Is.EqualTo(0UL));
                Assert.That(RoamingNetworkCommit.TryParse(start.ToJSON(),  out _, out var startError),  Is.True, startError);

            }

        }

        #endregion

        #region P3: no effectiveTree ETag in a precondition

        [Test]
        public void A_precondition_naming_an_effectiveTree_ETag_is_refused()
        {

            var effectiveTree  = ETag.Compute(ETagFormat.EffectiveTree, ETagHashAlgorithm.SHA256, Encoding.UTF8.GetBytes("tree"));
            var json           = ETag.Compute(ETagFormat.JSON,          ETagHashAlgorithm.SHA256, Encoding.UTF8.GetBytes("{}"));

            static JObject Precondition(ETag ETag)

                => new (new JProperty(RoamingNetworkPrecondition.PropertyKeys.EntityType,  "ChargingPool"),
                        new JProperty(RoamingNetworkPrecondition.PropertyKeys.EntityId,    "DE*GEF*P1"),
                        new JProperty(RoamingNetworkPrecondition.PropertyKeys.ETag,        ETag.ToJSON()));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(RoamingNetworkPrecondition.TryParse(Precondition(effectiveTree), out var refused, out var error),  Is.False);
                Assert.That(refused,  Is.Null);
                Assert.That(error,    Is.EqualTo("A precondition names no effectiveTree ETag: an entity has none!"));

                Assert.That(RoamingNetworkPrecondition.TryParse(Precondition(json), out var taken, out var takenError),  Is.True, takenError);
                Assert.That(taken!.ETag,  Is.EqualTo(json));

                Assert.That(() => new RoamingNetworkPrecondition("ChargingPool", "DE*GEF*P1", effectiveTree),
                            Throws.ArgumentException.With.Message.StartsWith("A precondition names no effectiveTree ETag: an entity has none!"));

            }

        }

        #endregion

        #region P2: a trust transition measured indented

        /// <summary>
        /// The size of the given JSON as WWCP_POI.TS writes it indented: two spaces per level, line feeds, "name": value.
        /// </summary>
        private static Int32 IndentedSize(JToken JSON)
        {

            using var text   = new StringWriter { NewLine = "\n" };
            using var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented, Indentation = 2, IndentChar = ' ' };

            JSON.WriteTo(writer);
            writer.Flush();

            return Encoding.UTF8.GetByteCount(text.ToString());

        }

        [Test]
        public void A_trust_transition_is_measured_indented()
        {

            JObject Transition(Int32 Padding)

                => new (new JProperty("@context",     TrustTransition.JSONLDContext),
                        new JProperty("checkpoints",  new JArray(new String('a', Padding))));

            var padding = TrustTransition.MaxSize - IndentedSize(Transition(0));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(IndentedSize(Transition(padding)),                       Is.EqualTo(TrustTransition.MaxSize));
                Assert.That(CanonicalJSON.ToUTF8Bytes(Transition(padding + 1)).Length,  Is.LessThan(TrustTransition.MaxSize), "canonically within the bound");

                // As large as it may be: read on, and refused for what it lacks.
                Assert.That(TrustTransition.TryParse(Transition(padding),     out _, out var atTheBound),  Is.False);
                Assert.That(atTheBound,  Is.EqualTo("The sequence of a trust transition is an integer from 0 to 31!"));

                // One byte more, indented.
                Assert.That(TrustTransition.TryParse(Transition(padding + 1), out _, out var beyond),      Is.False);
                Assert.That(beyond,      Is.EqualTo("Unsupported or excessive trust transition!"));

            }

        }

        [Test]
        public void A_trust_transition_of_many_small_values_is_measured_indented()
        {

            // Each value takes 4 bytes canonically, 9 indented.
            var transition = new JObject(new JProperty("@context",     TrustTransition.JSONLDContext),
                                         new JProperty("checkpoints",  new JArray(Enumerable.Repeat("a", 300_000))));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(CanonicalJSON.ToUTF8Bytes(transition).Length,  Is.LessThan   (TrustTransition.MaxSize));
                Assert.That(IndentedSize(transition),                       Is.GreaterThan(TrustTransition.MaxSize));
                Assert.That(TrustTransition.TryParse(transition, out _, out var error),  Is.False);
                Assert.That(error,  Is.EqualTo("Unsupported or excessive trust transition!"));
            }

        }

        #endregion

        #region P1: the operation deadline of a historical trust context

        [Test]
        public void A_historical_trust_context_is_used_only_within_its_operation_deadline()
        {

            var now      = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.ToUnixTimeSeconds());
            var history  = PriceStatementTests.Attested(now, out _, out var keyStatement);
            var anchor   = history.Head.RoamingNetwork.TrustAnchor();
            var clock    = now;

            Assert.That(HistoricalTrustContext.TryCreate(anchor, keyStatement, anchor.Keys, out var context, out var createError, Now: now, Clock: () => clock),  Is.True, createError);
            Assert.That(history.TryGetChargingStationProof(ChargingStation_Id.Parse("DE*GEF*S1"), out var proof, out var proofError),  Is.True, proofError);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(context!.ValidUntil,  Is.EqualTo(now.AddSeconds(60)));

                Assert.That(context.IsActive(out var atStart),                                  Is.True, atStart);
                Assert.That(context.TryGetAuthorityAt(now.AddMinutes(-1), out _, out var at0),  Is.True, at0);

                clock = now.AddMilliseconds(59_999);
                Assert.That(context.IsActive(out var justWithin),                               Is.True, justWithin);

                // At its end, and before it began.
                foreach (var outside in new[] { now.AddSeconds(60), now.AddHours(1), now.AddMilliseconds(-1) })
                {

                    clock = outside;

                    Assert.That(context.IsActive(out var error),                                          Is.False, outside.ToISO8601());
                    Assert.That(error,                                                                     Is.EqualTo("Historical authorization is outside its operation deadline!"));

                    Assert.That(context.TryGetAuthorityAt(now.AddMinutes(-1), out _, out var authorityError),  Is.False);
                    Assert.That(authorityError,                                                            Is.EqualTo("Historical authorization is outside its operation deadline!"));

                    Assert.That(AuthorizedChargingDocumentKeys.TryVerify(context, proof!, "DE*GEF*E1*1", "DE*GEF", now.AddMinutes(-1), out var keys, out var keysError),  Is.False);
                    Assert.That(keys,                                                                      Is.Null);
                    Assert.That(keysError,                                                                 Is.EqualTo("Historical authorization is outside its operation deadline!"));

                }

            }

        }

        [Test]
        public void A_trust_context_of_now_has_no_operation_deadline()
        {

            var now      = Timestamp.Now;
            var history  = PriceStatementTests.Attested(now, out _, out var keyStatement);
            var anchor   = history.Head.RoamingNetwork.TrustAnchor();

            Assert.That(RoamingNetworkTrustContext.TryCreate(anchor, keyStatement, anchor.Keys, out var context, out var error),  Is.True, error);
            Assert.That(HistoricalTrustContext.IsActive(context, out var active),  Is.True, active);

        }

        #endregion

        #region P12: the declared algorithm of a measurement key

        [Test]
        public void A_measurement_key_declaring_another_algorithm_than_its_own_is_refused()
        {

            var pair  = COSEKeyPair.NewEd25519();
            var spki  = Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded();

            JObject KeyJSON(JToken? Algorithm)
            {
                var json = new JObject(new JProperty("@id", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(spki))),
                                       new JProperty("key", Convert.ToBase64String(spki)));
                if (Algorithm is not null)
                    json.Add("algorithm", Algorithm);
                return json;
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(null),                           MeasurementKeyFormat.SPKIDER, out var undeclared, out _, out var undeclaredError), Is.True, undeclaredError);
                Assert.That(undeclared!.Algorithm, Is.EqualTo("EdDSA-Ed25519"));

                Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON("EdDSA-Ed25519"),                MeasurementKeyFormat.SPKIDER, out _, out _, out var declaredError),   Is.True, declaredError);

                foreach (var algorithm in new JToken[] { "Ed25519", "ECDSA-secp256r1", "eddsa-ed25519", JValue.CreateNull(), 6 })
                {
                    Assert.That(VerifiedMeasurementPublicKey.TryParse(KeyJSON(algorithm), MeasurementKeyFormat.SPKIDER, out var key, out var problem, out var error), Is.False, algorithm.ToString());
                    Assert.That(key,      Is.Null);
                    Assert.That(problem,  Is.EqualTo(MeasurementKeyProblem.InvalidKey));
                    Assert.That(error,    Is.EqualTo("The declared measurement key algorithm does not match the key!"));
                }

                Assert.That(new MeasurementPublicKey(spki).Algorithm, Is.EqualTo("EdDSA-Ed25519"));

            }

        }

        #endregion

        #region P17: invalid UTF-8 in a JSON document

        [Test]
        public void Invalid_UTF8_in_a_JSON_document_is_refused()
        {

            using (Assert.EnterMultipleScope())
            {

                foreach (var bytes in new Byte[][] {
                                          [ 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xC3, 0x28, 0x22, 0x7D ],   // {"a":"\xC3("}: a lead byte without its continuation
                                          [ 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xED, 0xA0, 0x80, 0x22, 0x7D ],   // a surrogate written as UTF-8
                                          [ 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xC0, 0xAF, 0x22, 0x7D ],   // an overlong '/'
                                          [ 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xFF, 0x22, 0x7D ]          // no UTF-8 at all
                                      })
                {

                    Assert.That(POIJSON.TryUTF8Text(bytes, out var text, out var error),  Is.False, Convert.ToHexString(bytes));
                    Assert.That(text,   Is.Null);
                    Assert.That(error,  Is.EqualTo("Invalid UTF-8 in JSON document!"));

                    Assert.That(() => POIJSON.UTF8Text(bytes),
                                Throws.TypeOf<FormatException>().With.Message.EqualTo("Invalid UTF-8 in JSON document!"));

                }

                Assert.That(POIJSON.TryUTF8Text("{\"a\":\"Größe 😀\"}"u8, out var valid, out var validError),  Is.True, validError);
                Assert.That(valid,  Is.EqualTo("{\"a\":\"Größe 😀\"}"));

            }

        }

        #endregion

        #region D51: a text ends where its pattern ends, not before a line feed

        /// <summary>
        /// In .NET a "$" also matches before a line feed at the end: the patterns of WWCP_POI3 end with "\z".
        /// </summary>
        [Test]
        public void No_pattern_ends_before_a_line_feed()
        {

            const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;

            var types      = typeof(TrustList).Assembly.GetTypes().Where(type => !type.ContainsGenericParameters).ToArray();
            var patterns   = types.SelectMany(type => type.GetMethods(Declared).
                                                           Where (method => method.ReturnType == typeof(System.Text.RegularExpressions.Regex) && method.GetParameters().Length == 0 && !method.IsSpecialName).
                                                           Select(method => (Name: $"{type.Name}.{method.Name}", Regex: (System.Text.RegularExpressions.Regex?) method.Invoke(null, null))).
                                                    Concat(type.GetFields(Declared).
                                                           Where (field  => field.FieldType == typeof(System.Text.RegularExpressions.Regex)).
                                                           Select(field  => (Name: $"{type.Name}.{field.Name}",   Regex: (System.Text.RegularExpressions.Regex?) field.GetValue(null))))).
                                   Where(pattern => pattern.Regex is not null).
                                   ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(patterns.Length,  Is.GreaterThanOrEqualTo(12), "The patterns are found.");
                Assert.That(patterns.Where(pattern => pattern.Regex!.ToString().EndsWith('$')).Select(pattern => pattern.Name),  Is.Empty);
            }

        }

        [Test]
        public void A_text_with_a_line_feed_at_its_end_is_refused()
        {

            var keyId = new String('a', 64);

            Boolean CuratorIsTaken(String KeyId)
                => TrustListCuratorAnchor.TryParse(new JObject(
                                                       new JProperty("@context",      TrustListCuratorAnchor.JSONLDContext),
                                                       new JProperty("issuerId",      "DE-NAP"),
                                                       new JProperty("minConsensus",  1),
                                                       new JProperty("holders",       new JArray(KeyId))
                                                   ), out _, out _);

            String? TransitionErrorOf(String Previous)
            {
                TrustTransition.TryParse(new JObject(
                                             new JProperty("@context",  TrustTransition.JSONLDContext),
                                             new JProperty("sequence",  1),
                                             new JProperty("previous",  Previous)
                                         ), out _, out var error);
                return error;
            }

            Boolean PolicyIsValid(String KeyId)
                => new EvidenceChainPolicy("1",
                                           new Dictionary<String, AlgorithmLifetime>          { ["sha256"]  = new (T0, T0.AddYears(1), T0.AddYears(2)) },
                                           new Dictionary<String, SignatureAlgorithmLifetime> { ["Ed25519"] = new (T0, T0.AddYears(1), T0.AddYears(2), 32) },
                                           [ "Ed25519" ],
                                           Revocations: [ new KeyRevocation(KeyId, T0) ]).IsValid;

            using (Assert.EnterMultipleScope())
            {

                Assert.That(CuratorIsTaken(keyId),                                                Is.True);
                Assert.That(CuratorIsTaken(keyId + "\n"),                                         Is.False);
                Assert.That(() => new TrustListCuratorAnchor("DE-NAP", [ [ keyId + "\n" ] ]),     Throws.ArgumentException);

                Assert.That(TransitionErrorOf(keyId),                                             Is.Not.EqualTo("Invalid predecessor of a trust transition!"));
                Assert.That(TransitionErrorOf(keyId + "\n"),                                      Is.EqualTo("Invalid predecessor of a trust transition!"));

                Assert.That(PolicyIsValid(keyId),                                                 Is.True);
                Assert.That(PolicyIsValid(keyId + "\n"),                                          Is.False);

                Assert.That(EVTalerStep.IsSessionId(new String('A', 22)),                         Is.True);
                Assert.That(EVTalerStep.IsSessionId(new String('A', 22) + "\n"),                  Is.False);

                Assert.That(EVTalerAmounts.TryParseTaler("EUR:3.25",   out _, out _, out _),      Is.True);
                Assert.That(EVTalerAmounts.TryParseTaler("EUR:3.25\n", out _, out _, out _),      Is.False);

            }

        }

        #endregion

        #region D53: a host with a dot at its end is the host without it

        [TestCase("https://nap.example.de/poi",     true)]
        [TestCase("https://nap.example.de./poi",    true)]
        [TestCase("https://127.0.0.1/poi",          false)]
        [TestCase("https://127.0.0.1./poi",         false)]
        [TestCase("https://127.1./poi",             false)]
        [TestCase("https://localhost./poi",         false)]
        [TestCase("https://poi.localhost./poi",     false)]
        [TestCase("https://poi.local./poi",         false)]
        [TestCase("https://example./poi",           false)]
        public void A_local_host_with_a_dot_at_its_end_is_not_public(String URL, Boolean Expected)
        {

            var ofPublication  = WitnessPublicationPolicy.TryGetPublicURL(URL, out _, out var error);
            var ofTrustList    = TrustListCuratorAnchor.  TryParse(new JObject(
                                                                       new JProperty("@context",      TrustListCuratorAnchor.JSONLDContext),
                                                                       new JProperty("issuerId",      "DE-NAP"),
                                                                       new JProperty("minConsensus",  1),
                                                                       new JProperty("holders",       new JArray(new String('a', 64))),
                                                                       new JProperty("urls",          new JArray(URL))
                                                                   ), out _, out var trustListError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(ofPublication,   Is.EqualTo(Expected), error);
                Assert.That(ofTrustList,     Is.EqualTo(Expected), trustListError);
                Assert.That(error,           Is.EqualTo(Expected ? null : "Publication sources require a public DNS hostname!"));
                Assert.That(trustListError,  Is.EqualTo(Expected ? null : "Invalid curator URLs!"));
            }

        }

        #endregion

    }

}

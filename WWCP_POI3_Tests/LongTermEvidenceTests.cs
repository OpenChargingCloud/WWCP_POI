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

using System.Globalization;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// The long-term checkpoint evidence chains (CheckpointEvidenceChain, P9) and trusted archive segments
    /// (TrustedArchiveSegment, P10) decided as WWCP_POI.TS 0.8.0 decides them: the vectors of Vectors/TS/long-term-evidence.json,
    /// each accepted one giving what WWCP_POI.TS gives, each refused one refused in the words of WWCP_POI.TS and "!",
    /// while its positive control is accepted.
    /// </summary>
    [TestFixture]
    public class LongTermEvidenceTests
    {

        #region Data

        private static JObject Vectors
            => TSVectors.Read("long-term-evidence");

        public static IEnumerable<TestCaseData> EvidenceChains()
            => ((JArray) Vectors["evidenceChains"]!).        OfType<JObject>().Select(vector => new TestCaseData(vector).SetName($"EvidenceChain({vector["id"]})"));

        public static IEnumerable<TestCaseData> TrustedArchiveSegments()
            => ((JArray) Vectors["trustedArchiveSegments"]!).OfType<JObject>().Select(vector => new TestCaseData(vector).SetName($"TrustedArchiveSegment({vector["id"]})"));

        #endregion


        #region EvidenceChain(Vector)

        [TestCaseSource(nameof(EvidenceChains))]
        public void EvidenceChain(JObject Vector)
            => Run(Vector, TryRunEvidenceChain);

        #endregion

        #region TrustedArchiveSegment(Vector)

        [TestCaseSource(nameof(TrustedArchiveSegments))]
        public void TrustedArchiveSegment(JObject Vector)
            => Run(Vector, TryRunTrustedArchiveSegment);

        #endregion

        #region VectorsAreLoaded()

        [Test]
        public void VectorsAreLoaded()
        {
            Assert.That(EvidenceChains().        Count(), Is.GreaterThanOrEqualTo(16));
            Assert.That(TrustedArchiveSegments().Count(), Is.GreaterThanOrEqualTo(10));
        }

        #endregion


        #region Policy_IsValid()

        private static EvidenceChainPolicy ValidPolicy()
        {

            var from        = DateTimeOffset.Parse("2026-01-01T00:00:00.000Z", CultureInfo.InvariantCulture);
            var until       = DateTimeOffset.Parse("2030-01-01T00:00:00.000Z", CultureInfo.InvariantCulture);
            var renewBefore = DateTimeOffset.Parse("2031-01-01T00:00:00.000Z", CultureInfo.InvariantCulture);

            return new EvidenceChainPolicy("1",
                                           new Dictionary<String, AlgorithmLifetime>          { ["sha512"]  = new (from, until, renewBefore) },
                                           new Dictionary<String, SignatureAlgorithmLifetime> { ["Ed25519"] = new (from, until, renewBefore, 32) },
                                           [ "Ed25519" ]);

        }

        /// <summary>
        /// A policy is one as WWCP_POI.TS validatePolicy decides: a version, known algorithms of lifetimes from before until
        /// not after renewBefore, keys of at least one byte, record algorithms among the signature algorithms, no negative
        /// witness count, revocations of 64 hex @ids.
        /// </summary>
        [Test]
        public void Policy_IsValid()
        {

            var policy = ValidPolicy();
            var rule   = policy.Signatures["Ed25519"];

            Assert.That(policy.IsValid, Is.True);

            Assert.That((policy with { Version           = " " }).IsValid,                                                                                 Is.False);
            Assert.That((policy with { RecordAlgorithms  = [] }).IsValid,                                                                                  Is.False);
            Assert.That((policy with { RecordAlgorithms  = [ "Ed448" ] }).IsValid,                                                                         Is.False);
            Assert.That((policy with { RequiredWitnesses = -1 }).IsValid,                                                                                  Is.False);
            Assert.That((policy with { Hashes            = new Dictionary<String, AlgorithmLifetime> { ["md5"] = policy.Hashes["sha512"] } }).IsValid,     Is.False);
            Assert.That((policy with { Hashes            = new Dictionary<String, AlgorithmLifetime> { ["sha512"] = new (rule.Until, rule.From, rule.RenewBefore) } }).IsValid, Is.False);
            Assert.That((policy with { Hashes            = new Dictionary<String, AlgorithmLifetime> { ["sha512"] = new (rule.From, rule.RenewBefore, rule.Until) } }).IsValid, Is.False);
            Assert.That((policy with { Signatures        = new Dictionary<String, SignatureAlgorithmLifetime> { ["RS256"]   = rule } }).IsValid,               Is.False);
            Assert.That((policy with { Signatures        = new Dictionary<String, SignatureAlgorithmLifetime> { ["Ed25519"] = rule with { MinPublicKeyBytes = 0 } } }).IsValid, Is.False);
            Assert.That((policy with { Revocations       = [ new KeyRevocation("ABCD", rule.From) ] }).IsValid,                                            Is.False);
            Assert.That((policy with { Revocations       = [ new KeyRevocation(new String('a', 64), rule.From) ] }).IsValid,                               Is.True);
            Assert.That((policy with { Hashes            = new Dictionary<String, AlgorithmLifetime>() }).IsValid,                                         Is.True);

        }

        #endregion


        #region (private) Run(Vector, Runner)

        private delegate Boolean Runner(JObject Case, out JObject? Actual, out String? ErrorResponse);

        private static void Run(JObject Vector, Runner Runner)
        {

            var ok = Runner(Vector, out var actual, out var errorResponse);

            if (Vector["expected"]!.Value<String>() == "refused")
            {

                Assert.That(Runner((JObject) Vector["control"]!, out _, out var controlError), Is.True, $"The positive control must be accepted: {controlError}");
                Assert.That(ok, Is.False, "Refused vector was accepted!");

                var reason = Vector["reason"]!.Value<String>()!;
                Assert.That(errorResponse, Is.EqualTo(reason.EndsWith('!') ? reason : reason + "!"));
                return;

            }

            Assert.That(ok, Is.True, errorResponse);

            var expected = (JObject) Vector["result"]!;

            foreach (var property in actual!.Properties().ToArray())
                if (expected[property.Name] is null)
                    actual.Remove(property.Name);

            Assert.That(CanonicalJSON.Serialize(actual), Is.EqualTo(CanonicalJSON.Serialize(expected)));

        }

        #endregion

        #region (private) TryAuthority(Case, out Authority, out ErrorResponse)

        private static Boolean TryAuthority(JObject                         Case,
                                            out RoamingNetworkTrustContext? Authority,
                                            out String?                     ErrorResponse)
        {

            Authority     = null;
            ErrorResponse = null;

            if (POIJSON.Read(Case["trustAnchor"]!.Value<String>()!) is not JObject anchorJSON ||
                !RoamingNetworkTrustAnchor.TryParse(anchorJSON, out var anchor, out ErrorResponse))
            {
                ErrorResponse ??= "Invalid trust anchor!";
                return false;
            }

            if (POIJSON.Read(Case["operator"]!.Value<String>()!) is not JObject operatorJSON ||
                !RoamingNetworkOperator.TryParse(operatorJSON, out var roamingNetworkOperator, out ErrorResponse) ||
                roamingNetworkOperator?.KeyStatement is null)
            {
                ErrorResponse ??= "Invalid roaming network operator!";
                return false;
            }

            return RoamingNetworkTrustContext.TryCreate(anchor,
                                                        roamingNetworkOperator.KeyStatement,
                                                        anchor.Holders.SelectMany(holder => holder),
                                                        out Authority,
                                                        out ErrorResponse,
                                                        OtherIdentityKeys: roamingNetworkOperator.IdentityKeys,
                                                        At:                DateTimeOffset.Parse(Case["at"]!.Value<String>()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal));

        }

        #endregion

        #region (private) Witnesses(Array)

        /// <summary>
        /// The witnesses of a vector, whose keys it gives as JSON text, with their keys as JSON.
        /// </summary>
        private static JArray Witnesses(JArray? Array)

            => new ((Array ?? []).OfType<JObject>().
                                  Select(witness => new JObject(new JProperty("witness", witness["witness"]),
                                                                new JProperty("key",     POIJSON.Read(witness["key"]!.Value<String>()!)))));

        #endregion

        #region (private) TryRunEvidenceChain(Case, out Actual, out ErrorResponse)

        private static Boolean TryRunEvidenceChain(JObject      Case,
                                                   out JObject? Actual,
                                                   out String?  ErrorResponse)
        {

            Actual = null;

            if (!TryAuthority(Case, out var authority, out ErrorResponse))
                return false;

            var roamingNetworkOperator  = POIJSON.Read(Case["operator"]!.Value<String>()!);
            var policyJSON              = (JObject) Case["policy"]!.DeepClone();

            if (policyJSON["witnesses"] is JArray witnesses)
                policyJSON["witnesses"] = Witnesses(witnesses);

            if (!EvidenceChainPolicy.TryParse(policyJSON, out var policy, out ErrorResponse))
                return false;

            var checkpoints   = ((JArray) Case["checkpoints"]!).Select(checkpoint => new ArchiveCheckpointEvidence(POIJSON.Read(checkpoint.Value<String>()!), roamingNetworkOperator)).ToArray();
            var chain         = ((JArray) Case["chain"]!).      Select(record     => new EvidenceChainEntry       (POIJSON.Read(record.    Value<String>()!), roamingNetworkOperator)).ToArray();
            var observations  = ((JArray) Case["observations"]!).OfType<JObject>().
                                    Select(observation => new EvidenceObservation(DateTimeOffset.Parse(observation["observedAt"]!.Value<String>()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                                                                                  observation["fullRecordSHA512"]!.Value<String>()!)).
                                    ToArray();

            if (!CheckpointEvidenceChain.TryVerify(authority!, checkpoints, chain, observations, policy, out var verified, out ErrorResponse))
                return false;

            Actual = verified.ToJSON();
            return true;

        }

        #endregion

        #region (private) TryRunTrustedArchiveSegment(Case, out Actual, out ErrorResponse)

        private static Boolean TryRunTrustedArchiveSegment(JObject      Case,
                                                           out JObject? Actual,
                                                           out String?  ErrorResponse)
        {

            Actual = null;

            if (!TryAuthority(Case, out var authority, out ErrorResponse))
                return false;

            var roamingNetworkOperator  = POIJSON.Read(Case["operator"]!.Value<String>()!);
            var evidence                = ((JArray) Case["evidence"]!).Select(checkpoint => new ArchiveCheckpointEvidence(POIJSON.Read(checkpoint.Value<String>()!), roamingNetworkOperator)).ToArray();

            if (!TrustedArchivePolicy.TryParse(new JObject(new JProperty("witnesses",         Witnesses(Case["witnesses"] as JArray)),
                                                           new JProperty("requiredWitnesses", Case["requiredWitnesses"] ?? new JValue(0))),
                                               out var policy,
                                               out ErrorResponse))
            {
                return false;
            }

            if (!POI.TrustedArchiveSegment.TryVerify(authority!, (JObject) POIJSON.Read(Case["segment"]!.Value<String>()!), evidence, policy, out var verified, out ErrorResponse))
                return false;

            Actual = verified.ToJSON();
            return true;

        }

        #endregion

    }

}

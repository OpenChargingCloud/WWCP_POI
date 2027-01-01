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

using System.Numerics;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// What a verifier is given is read as it is written: an integer beyond its range is refused, neither thrown nor cut to
    /// its last bits, and a timestamp in any other form than the one it is signed in is refused (SPECIFICATION.md, section 2).
    /// </summary>
    [TestFixture]
    public class ReadAsWrittenTests
    {

        #region (internal static) Beyond, Refusal(...), OnlyItsWrittenForm(...), NothingThrows(...)

        /// <summary>
        /// An integer beyond 64 bits, as Newtonsoft reads one.
        /// </summary>
        internal static JValue Beyond

            => new (BigInteger.Pow(10, 20));

        /// <summary>
        /// Reads a document: null where it is taken, and else why not.
        /// </summary>
        internal delegate String? Reader(JObject Document);

        /// <summary>
        /// What the given document is refused for with another value at the given path.
        /// </summary>
        internal static String? Refusal(JObject Document, String Path, JToken Value, Reader Read)
        {

            var changed = (JObject) Document.DeepClone();
            changed.SelectToken(Path, errorWhenNoMatch: true)!.Replace(Value);

            return Read(changed);

        }

        /// <summary>
        /// The timestamp at the given path is taken as it is written, and in no other form of the same moment.
        /// </summary>
        internal static void OnlyItsWrittenForm(JObject Document, String Path, Reader Read)
        {

            var written  = Document.SelectToken(Path, errorWhenNoMatch: true)!.Value<String>()!;
            var at       = DateTimeOffset.Parse(written);
            var refusal  = $"The '{Path[(Path.LastIndexOf('.') + 1)..]}' must be an ISO 8601 timestamp!";

            Assert.That(at.ToISO8601(),                                 Is.EqualTo(written));
            Assert.That(Refusal(Document, Path, written, Read),         Is.Null, Path);

            foreach (var other in new JToken[] {
                                      at.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                                      written.Replace("Z", ""),
                                      written.Replace("Z", "z"),
                                      written.Replace("Z", "+00:00"),
                                      written.Replace("Z", "0000Z"),
                                      written.Replace("T", " "),
                                      " " + written,
                                      at.ToOffset(TimeSpan.FromHours(2)).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"),
                                      at.ToString("yyyy-MM-ddT24:00:00.000Z"),
                                      "",
                                      at.ToUnixTimeMilliseconds(),
                                      Beyond,
                                      true,
                                      new JObject(),
                                      JValue.CreateNull()
                                  })
            {
                Assert.That(Refusal(Document, Path, other, Read),       Is.EqualTo(refusal), $"{Path}: '{other}'");
            }

        }

        /// <summary>
        /// Whatever stands at any place of the given document, it is refused or taken, but never thrown.
        /// </summary>
        internal static void NothingThrows(JObject Document, Reader Read)
        {

            Assert.That(Read(Document), Is.Null);

            foreach (var path in Document.Descendants().Where(token => token is JValue).Select(token => token.Path).ToArray())
                foreach (var value in new JToken[] { 5, true, "", new JObject(), new JArray(), JValue.CreateNull(), Beyond })
                    Assert.That(() => Refusal(Document, path, value, Read),  Throws.Nothing, $"{path}: {value}");

        }

        #endregion


        #region A_witness_publication_policy_is_read_as_it_is_written()

        [Test]
        public void A_witness_publication_policy_is_read_as_it_is_written()
        {

            var policy = (JObject) TSVectors.Read("price-publication")["policy"]!.DeepClone();

            static String? Read(JObject JSON)
                => WitnessPublicationPolicy.TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal(policy, "requiredOrganizations",      1,     Read),  Is.Null);
                Assert.That(Refusal(policy, "requiredOrganizations",      16,    Read),  Is.Null);
                Assert.That(Refusal(policy, "witnesses[0].clockErrorMs",  0,     Read),  Is.Null);
                Assert.That(Refusal(policy, "witnesses[0].clockErrorMs",  300000, Read), Is.Null);

                foreach (var value in new JToken[] { Beyond, 0, 17, 4294967298, "2", 2.0, true, new JObject() })
                    Assert.That(Refusal(policy, "requiredOrganizations",      value, Read),  Is.EqualTo("The required organizations of a witness publication policy are an integer from 1 to 16!"), value.ToString());

                foreach (var value in new JToken[] { Beyond, -1, 300001, 4294967296, "2000", 2000.0, true, new JObject() })
                    Assert.That(Refusal(policy, "witnesses[0].clockErrorMs",  value, Read),  Is.EqualTo("The accepted clock error of a witness is an integer of milliseconds from 0 to 300000!"), value.ToString());

                OnlyItsWrittenForm(policy, "witnesses[0].notBefore", Read);
                OnlyItsWrittenForm(policy, "witnesses[1].notAfter",  Read);
                NothingThrows     (policy, Read);

            }

        }

        #endregion

        #region A_price_publication_receipt_is_read_as_it_is_written()

        [Test]
        public void A_price_publication_receipt_is_read_as_it_is_written()
        {

            var receipt = (JObject) TSVectors.Read("price-publication")["variants"]!["session-before-start.chargy"]!["publicationReceipts"]![0]!.DeepClone();

            static String? Read(JObject JSON)
                => PricePublicationReceipt.TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {
                OnlyItsWrittenForm(receipt, "observedAt", Read);
                OnlyItsWrittenForm(receipt, "signedAt",   Read);
                NothingThrows     (receipt, Read);
            }

        }

        #endregion

        #region A_session_price_agreement_is_read_as_it_is_written()

        [Test]
        public void A_session_price_agreement_is_read_as_it_is_written()
        {

            var agreement = (JObject) TSVectors.Read("price-publication")["variants"]!["session-before-start.chargy"]!["agreement"]!.DeepClone();

            static String? Read(JObject JSON)
                => SessionPriceAgreement.TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {
                OnlyItsWrittenForm(agreement, "chargingStarted", Read);
                OnlyItsWrittenForm(agreement, "signedAt",        Read);
                NothingThrows     (agreement, Read);
            }

        }

        #endregion

        #region A_trust_transition_is_read_as_it_is_written()

        [Test]
        public void A_trust_transition_is_read_as_it_is_written()
        {

            var transition = (JObject) TSVectors.Read("trust-transitions")["policy"]!.DeepClone();

            static String? Read(JObject JSON)
                => TrustTransition.TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {

                foreach (var value in new JToken[] { Beyond, -1, 32, 4294967296, "0", 0.0, true, new JObject() })
                    Assert.That(Refusal(transition, "sequence", value, Read),  Is.EqualTo("The sequence of a trust transition is an integer from 0 to 31!"), value.ToString());

                OnlyItsWrittenForm(transition, "signedAt",   Read);
                OnlyItsWrittenForm(transition, "validUntil", Read);
                NothingThrows     (transition, Read);

            }

        }

        #endregion

        #region The_policies_of_archived_evidence_are_read_as_they_are_written()

        [Test]
        public void The_policies_of_archived_evidence_are_read_as_they_are_written()
        {

            const String Trusted  = "Invalid trusted archive policy!";

            var chain   = (JObject) TSVectors.Read("long-term-evidence")["evidenceChains"]![0]!["policy"]!.DeepClone();
            chain["requiredWitnesses"] = 0;
            chain.Remove("witnesses");

            var archive = new JObject(new JProperty("requiredWitnesses", 1));

            static String? ReadChain(JObject JSON)
                => EvidenceChainPolicy. TryParse(JSON, out _, out var error) ? null : error;

            static String? ReadArchive(JObject JSON)
                => TrustedArchivePolicy.TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {

                foreach (var value in new JToken[] { Beyond, "1", 1.0, true, new JObject() })
                {
                    Assert.That(Refusal(chain,   "requiredWitnesses",                     value, ReadChain),    Is.EqualTo(EvidenceChainPolicy.Invalid), value.ToString());
                    Assert.That(Refusal(chain,   "signatures.Ed25519.minPublicKeyBytes",  value, ReadChain),    Is.EqualTo(EvidenceChainPolicy.Invalid), value.ToString());
                    Assert.That(Refusal(archive, "requiredWitnesses",                     value, ReadArchive),  Is.EqualTo(Trusted),                     value.ToString());
                }

                Assert.That(Refusal(archive, "requiredWitnesses",  -1,          ReadArchive),  Is.EqualTo(Trusted));
                Assert.That(Refusal(archive, "requiredWitnesses",  4294967296,  ReadArchive),  Is.EqualTo(Trusted));
                Assert.That(Refusal(archive, "requiredWitnesses",  4294967295,  ReadArchive),  Is.Null);

                NothingThrows(chain,   ReadChain);
                NothingThrows(archive, ReadArchive);

            }

        }

        #endregion

    }

}

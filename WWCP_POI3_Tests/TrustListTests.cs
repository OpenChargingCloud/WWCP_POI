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

using Org.BouncyCastle.Crypto.Parameters;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Verifier
{

    /// <summary>
    /// Curator-signed trust and witness discovery lists, quorum verification, sequence anti-rollback, anti-Sybil checks,
    /// review-before-trust diffing/materialization, and POI_API HTTP serving (SPECIFICATION.md, section 13.4).
    /// </summary>
    [TestFixture]
    public class TrustListTests
    {

        private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-10-17T12:00:00.000Z");

        private static (Ed25519PrivateKeyParameters Priv, POIPublicKey Pub) EdKey(Byte SeedByte,
                                                                                  String? Holder          = null,
                                                                                  String[]? Usages        = null)
        {
            var seed = new Byte[32];
            Array.Fill(seed, SeedByte);
            var priv = new Ed25519PrivateKeyParameters(seed, 0);
            var pub  = POIPublicKey.From(priv, Holder: Holder, Usages: Usages);
            return (priv, pub);
        }

        private static JObject EmbeddedKey(POIPublicKey Key)
        {
            var j = Key.ToJSON();
            j.Remove("@context");
            return j;
        }

        private static JObject EmbeddedAnchor(RoamingNetworkTrustAnchor Anchor)
        {
            var j = Anchor.ToJSON();
            j.Remove("@context");
            return j;
        }


        [Test]
        public void QuorumVerification_SequenceSuccession_AntiSybil_AndReviewBeforeTrust_WorkEndToEnd()
        {

            var (curAPriv, curAPub) = EdKey(0x11, Holder: "NAP-Authority-A");
            var (curBPriv, curBPub) = EdKey(0x22, Holder: "NAP-Authority-B");
            var (_,        curCPub) = EdKey(0x33, Holder: "NAP-Authority-C");

            var (rno1Priv, rno1Pub) = EdKey(0x41, Holder: "RNO-Alpha");
            var (_,        rno2Pub) = EdKey(0x42, Holder: "RNO-Beta");

            var (_, wit1CpPub)  = EdKey(0x51);
            var (_, wit1PubPub) = EdKey(0x52, Usages: [ POIKeyUsages.WitnessPublications ]);
            var (_, wit2PubPub) = EdKey(0x61, Usages: [ POIKeyUsages.WitnessPublications ]);

            var curatorKeys = new[] { curAPub, curBPub, curCPub }.OrderBy(k => k.Id, StringComparer.Ordinal).ToArray();
            var curatorAnchor = new TrustListCuratorAnchor(
                                    "DE-NAP",
                                    [ [ curAPub.Id ], [ curBPub.Id ], [ curCPub.Id ] ],
                                    MinConsensus: 2,
                                    URLs: [ "https://nap.example.de/poi/trustLists/DE-NAP" ]
                                );

            var rn1Anchor = new RoamingNetworkTrustAnchor(
                                RoamingNetwork_Id.Parse("rn1"),
                                [ URL.Parse("https://hub.example.org/poi/RNs/rn1") ],
                                [ [ rno1Pub.Id ], [ rno2Pub.Id ] ],
                                2,
                                I18NString.Create(Languages.en, "Example Network")
                            );

            var unsignedV0 = new JObject {
                ["@context"]    = TrustList.JSONLDContext,
                ["issuer"]      = new JObject {
                    ["id"]           = "DE-NAP",
                    ["name"]         = new JObject { ["en"] = "German National Access Point" },
                    ["url"]          = "https://nap.example.de/poi/trustLists/DE-NAP",
                    ["minConsensus"] = 2,
                    ["identityKeys"] = new JArray(curatorKeys.Select(EmbeddedKey))
                },
                ["sequence"]    = 0,
                ["signedAt"]    = T0.ToISO8601(),
                ["validUntil"]  = T0.AddDays(30).ToISO8601(),
                ["networks"]    = new JArray(new JObject {
                    ["trustAnchor"]   = EmbeddedAnchor(rn1Anchor),
                    ["operatorId"]    = "DE*RNO",
                    ["jurisdictions"] = new JArray("AUT", "DEU")
                }),
                ["witnesses"]   = new JArray(
                    new JObject {
                        ["id"]               = "WITNESS-1",
                        ["organization"]     = "PTB Metrology Witness",
                        ["networks"]         = new JArray("rn1"),
                        ["checkpointKeys"]   = new JArray(EmbeddedKey(wit1CpPub)),
                        ["publicationKeys"]  = new JArray(EmbeddedKey(wit1PubPub)),
                        ["clockErrorMs"]     = 1500,
                        ["notBefore"]        = T0.AddDays(-1).ToISO8601(),
                        ["notAfter"]         = T0.AddDays(365).ToISO8601(),
                        ["journalURL"]       = "https://witness1.example.org/poi/witness/journal",
                        ["receiptEndpoints"] = new JArray("https://witness1.example.org/poi/witness/pricePublicationReceipts")
                    },
                    new JObject {
                        ["id"]               = "WITNESS-2",
                        ["organization"]     = "ADAC Consumer Witness",
                        ["networks"]         = new JArray("rn1"),
                        ["publicationKeys"]  = new JArray(EmbeddedKey(wit2PubPub)),
                        ["clockErrorMs"]     = 2000,
                        ["notBefore"]        = T0.AddDays(-1).ToISO8601(),
                        ["notAfter"]         = T0.AddDays(365).ToISO8601(),
                        ["receiptEndpoints"] = new JArray("https://witness2.example.org/poi/witness/pricePublicationReceipts")
                    }
                )
            };

            // 1 signature (< minConsensus 2) must fail verification:
            var oneSigV0 = (JObject) unsignedV0.DeepClone();
            oneSigV0["signatures"] = new JArray(TrustList.CreateSignature(unsignedV0, curAPriv, curAPub.Id, COSEAlgorithm.Ed25519));
            Assert.That(TrustList.TryParse(oneSigV0, out var parsedOneSig, out var pErr1), Is.True, pErr1);
            Assert.That(parsedOneSig!.TryVerify(curatorAnchor, out _, out var qErr, At: T0.AddMinutes(5)), Is.False);
            Assert.That(qErr, Does.Contain("requiring 2"));

            // 2-of-3 curator signatures verify:
            var signedV0 = (JObject) unsignedV0.DeepClone();
            signedV0["signatures"] = new JArray(
                TrustList.CreateSignature(unsignedV0, curAPriv, curAPub.Id, COSEAlgorithm.Ed25519),
                TrustList.CreateSignature(unsignedV0, curBPriv, curBPub.Id, COSEAlgorithm.Ed25519)
            );
            Assert.That(TrustList.TryParse(signedV0, out var listV0, out var pErr2), Is.True, pErr2);
            Assert.That(listV0!.TryVerify(curatorAnchor, out var verifiedV0, out var vErr0, At: T0.AddMinutes(5)), Is.True, vErr0);

            // Verified only at a time its signedAt ... validUntil encloses:
            Assert.That(listV0.TryVerify(curatorAnchor, out _, out var atErr, At: listV0.SignedAt),   Is.True, atErr);
            Assert.That(listV0.TryVerify(curatorAnchor, out _, out atErr,     At: listV0.ValidUntil), Is.True, atErr);
            foreach (var at in new[] { listV0.SignedAt.AddMilliseconds(-1), listV0.ValidUntil.AddMilliseconds(1) })
            {
                Assert.That(listV0.TryVerify(curatorAnchor, out _, out atErr, At: at), Is.False);
                Assert.That(atErr, Is.EqualTo("Trust list is not valid at the evaluation timestamp!"));
            }

            // Anti-Sybil refusal: reusing wit1PubPub under WITNESS-2 (different organization) is refused on parse!
            var sybilJson = (JObject) signedV0.DeepClone();
            sybilJson["witnesses"]![1]!["publicationKeys"] = new JArray(EmbeddedKey(wit1PubPub));
            Assert.That(TrustList.TryParse(sybilJson, out _, out var sybilErr), Is.False);
            Assert.That(sybilErr, Does.Contain("different organizations"));

            // RNO/witness key-separation refusal: RNO identity key cannot appear as a witness key!
            var rnoCollision = (JObject) signedV0.DeepClone();
            var (_, rnoAsCp) = EdKey(0x41); // identical COSE thumbprint to rno1Pub!
            rnoCollision["witnesses"]![0]!["checkpointKeys"] = new JArray(EmbeddedKey(rnoAsCp));
            Assert.That(TrustList.TryParse(rnoCollision, out _, out var rnoCollErr), Is.False);
            Assert.That(rnoCollErr, Does.Contain("roaming network operator identity key"));

            // Sequence 1 succession & anti-rollback:
            var unsignedV1 = (JObject) unsignedV0.DeepClone();
            unsignedV1["sequence"]   = 1;
            unsignedV1["previous"]   = listV0.Digest;
            unsignedV1["signedAt"]   = T0.AddHours(1).ToISO8601();
            unsignedV1["validUntil"] = T0.AddDays(31).ToISO8601();
            var signedV1 = (JObject) unsignedV1.DeepClone();
            signedV1["signatures"] = new JArray(
                TrustList.CreateSignature(unsignedV1, curAPriv, curAPub.Id, COSEAlgorithm.Ed25519),
                TrustList.CreateSignature(unsignedV1, curBPriv, curBPub.Id, COSEAlgorithm.Ed25519)
            );
            Assert.That(TrustList.TryParse(signedV1, out var listV1, out _), Is.True);
            Assert.That(listV1!.TryVerify(curatorAnchor, out var verifiedV1, out var vErr1, At: T0.AddHours(2), Previous: listV0.ChainState), Is.True, vErr1);

            // Replaying V0 against V1 state fails anti-rollback:
            Assert.That(listV0.TryVerify(curatorAnchor, out _, out var rbErr, At: T0.AddHours(2), Previous: listV1.ChainState), Is.False);
            Assert.That(rbErr, Does.Contain("previous sequence"));

            // Review-before-trust: empty selection imports NOTHING!
            var reviewInitial = TrustListReview.Create(verifiedV1!);
            Assert.That(reviewInitial.Networks[0].DiffStatus,  Is.EqualTo("new"));
            Assert.That(reviewInitial.Witnesses[0].DiffStatus, Is.EqualTo("new"));
            Assert.That(reviewInitial.TryApplySelection(out var emptySel, out _), Is.True);
            Assert.That(emptySel!.TrustAnchors, Is.Empty);
            Assert.That(emptySel.Witnesses,     Is.Empty);

            // Explicit approval materializes TrustAnchor, TrustedWitnesses & WitnessPublicationPolicy:
            Assert.That(reviewInitial.TryApplySelection(
                            out var selected,
                            out var selErr,
                            ApprovedNetworkIds: [ "rn1" ],
                            ApprovedWitnessIds: [ "WITNESS-1", "WITNESS-2" ]),
                        Is.True, selErr);

            Assert.That(selected!.TrustAnchors.ContainsKey("rn1"), Is.True);
            Assert.That(selected.CheckpointWitnessesFor("rn1").Length, Is.EqualTo(1));
            Assert.That(selected.TryCreatePublicationPolicy("rn1", 2, out var pubPolicy, out var ppErr), Is.True, ppErr);
            Assert.That(pubPolicy!.Witnesses.Length, Is.EqualTo(2));

            // Quorum-downgrade warning guard when existing local anchor has minConsensus 3 > candidate 2:
            var stricterLocal = new RoamingNetworkTrustAnchor(
                                    RoamingNetwork_Id.Parse("rn1"),
                                    [ URL.Parse("https://hub.example.org/poi/RNs/rn1") ],
                                    [ [ rno1Pub.Id ], [ rno2Pub.Id ], [ curCPub.Id ] ],
                                    3
                                );
            var downgradeReview = TrustListReview.Create(verifiedV1!, LocalAnchors: [ stricterLocal ]);
            Assert.That(downgradeReview.Networks[0].DiffStatus, Is.EqualTo("quorum-downgrade-warning"));
            Assert.That(downgradeReview.TryApplySelection(out _, out var dgErr, ApprovedNetworkIds: [ "rn1" ]), Is.False);
            Assert.That(dgErr, Does.Contain("quorum-downgrade-warning"));
            Assert.That(downgradeReview.TryApplySelection(out var forcedSel, out _, ApprovedNetworkIds: [ "rn1" ], AllowWarnings: true), Is.True);
            Assert.That(forcedSel!.TrustAnchors.ContainsKey("rn1"), Is.True);

        }


        [Test]
        public async Task POI_API_ServesPublishedTrustListsOverHTTP()
        {

            var (curPriv, curPub) = EdKey(0x77, Holder: "Assoc");
            var (_,       rnoPub) = EdKey(0x88, Holder: "RNO");

            var rnAnchor = new RoamingNetworkTrustAnchor(
                               RoamingNetwork_Id.Parse("rn1"),
                               [ URL.Parse("https://hub.example.org/poi/RNs/rn1") ],
                               [ [ rnoPub.Id ] ],
                               1
                           );

            var unsigned = new JObject {
                ["@context"]   = TrustList.JSONLDContext,
                ["issuer"]     = new JObject {
                    ["id"]           = "DE-ASSOC",
                    ["identityKeys"] = new JArray(EmbeddedKey(curPub))
                },
                ["sequence"]   = 0,
                ["signedAt"]   = T0.ToISO8601(),
                ["validUntil"] = T0.AddDays(7).ToISO8601(),
                ["networks"]   = new JArray(new JObject { ["trustAnchor"] = EmbeddedAnchor(rnAnchor) })
            };
            unsigned["signatures"] = new JArray(TrustList.CreateSignature(unsigned, curPriv, curPub.Id, COSEAlgorithm.Ed25519));
            Assert.That(TrustList.TryParse(unsigned, out var list, out var err), Is.True, err);

            await using var httpServer = new HTTPServer(
                                             IPAddress: IPv4Address.Localhost,
                                             TCPPort:   IPPort.Zero,
                                             AutoStart: true
                                         );
            await using var api = new POI_API(httpServer);
            api.SetTrustList(list!);

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{httpServer.TCPPort}") };

            var allJson = (JObject) POIJSON.Read(await http.GetStringAsync("/trustLists"));
            Assert.That((allJson["trustLists"] as JArray)?.Count, Is.EqualTo(1));

            var singleText = await http.GetStringAsync("/trustLists/DE-ASSOC");
            Assert.That(TrustList.TryParse(singleText, out var fetched, out _), Is.True);
            Assert.That(fetched!.Digest, Is.EqualTo(list!.Digest));

        }

        /// <summary>
        /// An integer of a curator anchor or a trust list beyond its range is refused, neither thrown nor cut to its last bits.
        /// </summary>
        [Test]
        public void Curator_anchors_and_trust_lists_are_read_as_they_are_written()
        {

            var (curatorPriv, curatorPub) = EdKey(0x11);
            var (_, witnessPub)           = EdKey(0x52, Usages: [ POIKeyUsages.WitnessPublications ]);

            var anchor = new JObject(
                             new JProperty("issuerId",      "DE-NAP"),
                             new JProperty("holders",       new JArray(new JArray(new String('a', 64)), new JArray(new String('b', 64)))),
                             new JProperty("minConsensus",  2)
                         );

            var list   = new JObject {
                ["@context"]    = TrustList.JSONLDContext,
                ["issuer"]      = new JObject {
                    ["id"]           = "DE-NAP",
                    ["minConsensus"] = 1,
                    ["identityKeys"] = new JArray(EmbeddedKey(curatorPub))
                },
                ["sequence"]    = 0,
                ["signedAt"]    = T0.ToISO8601(),
                ["validUntil"]  = T0.AddDays(30).ToISO8601(),
                ["witnesses"]   = new JArray(new JObject {
                    ["id"]               = "WITNESS-1",
                    ["organization"]     = "PTB Metrology Witness",
                    ["networks"]         = new JArray("rn1"),
                    ["publicationKeys"]  = new JArray(EmbeddedKey(witnessPub)),
                    ["clockErrorMs"]     = 1500,
                    ["notBefore"]        = T0.AddDays(-1).ToISO8601(),
                    ["notAfter"]         = T0.AddDays(365).ToISO8601()
                })
            };
            list["signatures"] = new JArray(TrustList.CreateSignature(list, curatorPriv, curatorPub.Id, COSEAlgorithm.Ed25519));

            static String? ReadAnchor(JObject JSON)
                => TrustListCuratorAnchor.TryParse(JSON, out _, out var error) ? null : error;

            static String? ReadList(JObject JSON)
                => TrustList.             TryParse(JSON, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {

                foreach (var value in new JToken[] { ReadAsWrittenTests.Beyond, 0, 3, 257, 4294967297, "1", 1.0, true, new JObject() })
                {
                    Assert.That(ReadAsWrittenTests.Refusal(anchor, "minConsensus",               value, ReadAnchor),  Is.EqualTo("Invalid curator minConsensus!"), value.ToString());
                    Assert.That(ReadAsWrittenTests.Refusal(list,   "issuer.minConsensus",        value, ReadList),    Is.EqualTo("Invalid curator minConsensus!"), value.ToString());
                }

                foreach (var value in new JToken[] { ReadAsWrittenTests.Beyond, -1, 300001, 4294967296, "1", 1.0, true, new JObject() })
                    Assert.That(ReadAsWrittenTests.Refusal(list,   "witnesses[0].clockErrorMs",  value, ReadList),    Is.EqualTo("Witness clockErrorMs must be an integer from 0 to 300000!"), value.ToString());

                ReadAsWrittenTests.NothingThrows((JObject) POIJSON.Read(anchor.ToString()), ReadAnchor);
                ReadAsWrittenTests.NothingThrows((JObject) POIJSON.Read(list.  ToString()), ReadList);

            }

        }

    }

}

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

using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.WWCP.POI.tests.Proofs;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Verifier
{

    /// <summary>
    /// Which signatures of a checkpoint evidence record count: those in algorithms the record names and the verifier
    /// accepts, post-quantum ones unless the verifier says otherwise (SPECIFICATION.md 14.13).
    /// </summary>
    [TestFixture]
    public class CheckpointEvidenceAlgorithmTests
    {

        #region Data

        private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.AddHours(-1).ToUnixTimeSeconds());

        private sealed record Signer(AsymmetricKeyParameter  PrivateKey,
                                     POIPublicKey            PublicKey,
                                     COSEAlgorithm           Algorithm,
                                     String                  Role,
                                     String                  Name);

        private sealed record Scenario(RoamingNetworkTrustContext  TrustContext,
                                       JObject                     Operator,
                                       RoamingNetworkCheckpoint    Checkpoint,
                                       Signer                      AlphaPQ,
                                       Signer                      BetaPQ,
                                       Signer                      AlphaEd,
                                       Signer                      BetaEd,
                                       Signer                      WitnessPQ,
                                       Signer                      WitnessEd,
                                       IReadOnlyList<TrustedWitness> Witnesses);

        #endregion

        #region (private static) EdKey(...) / MLDsaKey(...)

        private static (AsymmetricKeyParameter Priv, POIPublicKey Pub) EdKey(Byte SeedByte, String? Holder = null, String[]? Usages = null)
        {
            var seed = new Byte[32];
            Array.Fill(seed, SeedByte);
            var priv = new Ed25519PrivateKeyParameters(seed, 0);
            return (priv, POIPublicKey.From(priv, Holder: Holder, Usages: Usages, NotAfter: T0.AddYears(1)));
        }

        private static (AsymmetricKeyParameter Priv, POIPublicKey Pub) MLDsaKey(Byte SeedByte, String? Holder = null, String[]? Usages = null)
        {
            var seed = new Byte[32];
            Array.Fill(seed, SeedByte);
            var priv = MLDsaPrivateKeyParameters.FromSeed(COSEAlgorithm.MLDsa65.MLDsaParameterSet!, seed);
            return (priv, POIPublicKey.From(priv, Holder: Holder, Usages: Usages, NotAfter: T0.AddYears(1)));
        }

        #endregion

        #region (private static) NewScenario()

        /// <summary>
        /// A network whose operator Alpha and Beta (2 of 2) each hold an ML-DSA-65 and an Ed25519 signing key, with a
        /// checkpoint to re-attest, and WITNESS-1 holding an ML-DSA-65 and an Ed25519 key, both trusted.
        /// </summary>
        private static Scenario NewScenario()
        {

            var (alphaIdPriv,  alphaIdPub)  = EdKey   (0x81, Holder: "Alpha");
            var (betaIdPriv,   betaIdPub)   = EdKey   (0x82, Holder: "Beta");
            var (alphaPQPriv,  alphaPQPub)  = MLDsaKey(0x83, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (betaPQPriv,   betaPQPub)   = MLDsaKey(0x84, Holder: "Beta",  Usages: [ POIKeyUsages.Party ]);
            var (alphaEdPriv,  alphaEdPub)  = EdKey   (0x85, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (betaEdPriv,   betaEdPub)   = EdKey   (0x86, Holder: "Beta",  Usages: [ POIKeyUsages.Party ]);
            var (witPQPriv,    witPQPub)    = MLDsaKey(0x87);
            var (witEdPriv,    witEdPub)    = EdKey   (0x88);

            var baseNet = StationProofTests.NewNetwork();
            var rnId    = baseNet.Id;
            var rnoId   = baseNet.Operator!.Id;
            var rnoStr  = rnoId.ToString();

            var orderedIds = new[] { alphaIdPub, betaIdPub }.OrderBy(k => k.Id, StringComparer.Ordinal).ToArray();
            var ks = RoamingNetworkKeyStatement.Create(
                         [ (alphaIdPriv, COSEAlgorithm.Ed25519),
                           (betaIdPriv,  COSEAlgorithm.Ed25519) ],
                         2, rnId, rnoId, orderedIds,
                         T0, T0.AddDays(30));

            var certs = new[] {
                            RoamingNetworkSigningKeyCertificate.Create(alphaIdPriv, COSEAlgorithm.Ed25519, rnoId, alphaPQPub, T0),
                            RoamingNetworkSigningKeyCertificate.Create(betaIdPriv,  COSEAlgorithm.Ed25519, rnoId, betaPQPub,  T0),
                            RoamingNetworkSigningKeyCertificate.Create(alphaIdPriv, COSEAlgorithm.Ed25519, rnoId, alphaEdPub, T0),
                            RoamingNetworkSigningKeyCertificate.Create(betaIdPriv,  COSEAlgorithm.Ed25519, rnoId, betaEdPub,  T0)
                        }.OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).ToArray();

            var netJson = baseNet.ToJSON(IncludeETags: false);
            var opJson  = (JObject) netJson["operator"]!;
            opJson.Remove("signingKeys");
            opJson["minConsensus"]           = 2;
            opJson["identityKeys"]           = new JArray(orderedIds.Select(k => k.ToJSON(Embedded: true)));
            opJson["keyStatement"]           = ks.ToJSON(Embedded: true);
            opJson["signingKeyCertificates"] = new JArray(certs.Select(c => c.ToJSON(Embedded: true)));
            Assert.That(RoamingNetwork.TryParse(netJson, out var network, out var netErr), Is.True, netErr);

            var anchor = new RoamingNetworkTrustAnchor(
                             rnId,
                             [ URL.Parse("https://poi.example.org/RNs/rn1") ],
                             orderedIds.Select(k => (IEnumerable<String>) [ k.Id ]),
                             2);

            var rnoSignerA = new RoamingNetworkCommitSigner(alphaEdPriv, alphaEdPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);
            var rnoSignerB = new RoamingNetworkCommitSigner(betaEdPriv,  betaEdPub.Id,  COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);

            var history = RoamingNetworkHistory.Start(network!);
            history.AttestationValidity = TimeSpan.FromHours(2);
            history.AttestationSigners  = [ rnoSignerA, rnoSignerB ];
            history.CheckpointSigners   = [ rnoSignerA, rnoSignerB ];
            Assert.That(history.TryAttest(out _, out var attErr, T0.AddMinutes(1)), Is.True, attErr);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var cpErr, CreatedAt: T0.AddMinutes(2)), Is.True, cpErr);

            Assert.That(RoamingNetworkTrustContext.TryCreate(anchor, ks, orderedIds.Select(k => k.Id), out var trustCtx, out var tcErr, At: T0.AddMinutes(10)),
                        Is.True, tcErr);

            const String rno = RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator;
            const String wit = RoamingNetworkCommitSignatureRoles.Witness;

            return new Scenario(
                       trustCtx!,
                       opJson,
                       checkpoint!,
                       new Signer(alphaPQPriv, alphaPQPub, COSEAlgorithm.MLDsa65, rno, rnoStr),
                       new Signer(betaPQPriv,  betaPQPub,  COSEAlgorithm.MLDsa65, rno, rnoStr),
                       new Signer(alphaEdPriv, alphaEdPub, COSEAlgorithm.Ed25519, rno, rnoStr),
                       new Signer(betaEdPriv,  betaEdPub,  COSEAlgorithm.Ed25519, rno, rnoStr),
                       new Signer(witPQPriv,   witPQPub,   COSEAlgorithm.MLDsa65, wit, "WITNESS-1"),
                       new Signer(witEdPriv,   witEdPub,   COSEAlgorithm.Ed25519, wit, "WITNESS-1"),
                       [ new TrustedWitness("WITNESS-1", witPQPub),
                         new TrustedWitness("WITNESS-1", witEdPub) ]
                   );

        }

        #endregion

        #region (private static) Record(...)

        /// <summary>
        /// The evidence record of the checkpoint of the scenario naming the given algorithms, signed by the given signers.
        /// </summary>
        private static JObject Record(Scenario                Scenario,
                                      IEnumerable<String>     SignatureAlgorithms,
                                      IEnumerable<Signer>     Signers)
        {

            var unsigned = CheckpointEvidenceRecord.BuildUnsignedContent(
                               "rn1", 1, 2, 0, null,
                               ETagHashAlgorithm.SHA512,
                               SignatureAlgorithms,
                               [ Scenario.Checkpoint ],
                               T0.AddMinutes(5));

            var record = (JObject) unsigned.DeepClone();
            record["signatures"] = new JArray(
                Signers.Select(signer => CheckpointEvidenceRecord.Sign(unsigned,
                                                                       signer.PrivateKey,
                                                                       signer.PublicKey.Id,
                                                                       signer.Algorithm,
                                                                       signer.Role,
                                                                       signer.Name,
                                                                       T0.AddMinutes(5)))
            );

            return record;

        }

        private static Boolean Verify(Scenario                                    Scenario,
                                      JObject                                     RecordJSON,
                                      CheckpointEvidencePolicy                    Policy,
                                      out VerifiedCheckpointEvidenceRecord?       Verified,
                                      out String?                                 ErrorResponse)
        {

            Assert.That(CheckpointEvidenceRecord.TryParse(RecordJSON, out var record, out var parseErr), Is.True, parseErr);

            return record!.TryVerify(Scenario.TrustContext,
                                     Scenario.Operator,
                                     [ Scenario.Checkpoint ],
                                     Policy,
                                     out Verified,
                                     out ErrorResponse);

        }

        #endregion


        /// <summary>
        /// A record names every checkpoint once, whatever sequences the entries of it have, and is refused when it is read.
        /// </summary>
        [Test]
        public void A_record_names_every_checkpoint_once()
        {

            var scenario  = NewScenario();
            var record    = Record(scenario, [ "ML-DSA-65" ], [ scenario.AlphaPQ, scenario.BetaPQ ]);
            var given     = (JObject) record["checkpoints"]![0]!;
            var sequence  = scenario.Checkpoint.Sequence;
            var itsId     = scenario.Checkpoint.Id.ToString();

            JObject Entry(String CheckpointId, UInt64 Sequence)
            {
                var entry = (JObject) given.DeepClone();
                entry["checkpointId"]  = CheckpointId;
                entry["sequence"]      = Sequence;
                return entry;
            }

            // With the root of its entries, so that nothing but the entries is wrong.
            String? Refusal(params JObject[] Entries)
            {

                var changed = (JObject) record.DeepClone();
                changed["checkpoints"]  = new JArray(Entries.Cast<Object>().ToArray());
                changed["archiveTree"]  = new JObject(
                                              new JProperty("@merkleRoot",  Convert.ToHexStringLower(
                                                                                POIMerkleTree.RootOfLeafHashes(
                                                                                    ETagHashAlgorithm.SHA512,
                                                                                    [.. Entries.Select(entry => POIMerkleTree.LeafHash(ETagHashAlgorithm.SHA512, CanonicalJSON.ToUTF8Bytes(entry))) ]
                                                                                ))),
                                              new JProperty("@size",        Entries.Length)
                                          );

                return CheckpointEvidenceRecord.TryParse(changed, out var parsed, out var error) ? null : parsed is null ? error : "It gives a record as well!";

            }

            var another  = new String('a', 64);
            var third    = new String('b', 64);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal(Entry(itsId,   sequence)),                                                                    Is.Null);
                Assert.That(Refusal(Entry(itsId,   sequence), Entry(another, sequence + 1), Entry(third, sequence + 2)),          Is.Null);

                Assert.That(Refusal(Entry(itsId,   sequence), Entry(itsId,   sequence + 1)),                                      Is.EqualTo("Checkpoint evidence entries must name every checkpoint once!"));
                Assert.That(Refusal(Entry(itsId,   sequence), Entry(another, sequence + 1), Entry(itsId,   sequence + 2)),        Is.EqualTo("Checkpoint evidence entries must name every checkpoint once!"));
                Assert.That(Refusal(Entry(another, sequence), Entry(itsId,   sequence + 1), Entry(another, sequence + 2)),        Is.EqualTo("Checkpoint evidence entries must name every checkpoint once!"));

                Assert.That(Refusal(Entry(itsId,   sequence), Entry(itsId,   sequence)),                                          Is.EqualTo("Checkpoint evidence entries must be strictly ordered by checkpoint sequence!"));

            }

        }

        /// <summary>
        /// What is no text or no integer of the record is refused, not taken for one, nor cut to its last bits.
        /// </summary>
        [Test]
        public void A_record_is_read_as_it_is_written()
        {

            var scenario  = NewScenario();
            var record    = (JObject) POIJSON.Read(Record(scenario, [ "ML-DSA-65" ], [ scenario.AlphaPQ, scenario.BetaPQ ]).ToString());
            var beyond    = new JValue(System.Numerics.BigInteger.Pow(10, 20));

            String? Refusal(String Path, JToken Value)
            {
                var changed = (JObject) record.DeepClone();
                changed.SelectToken(Path)!.Replace(Value);
                return CheckpointEvidenceRecord.TryParse(changed, out var parsed, out var error) ? null : parsed is null ? error : "It gives a record as well!";
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal("targetEpoch",      4294967295),       Is.Null);
                Assert.That(Refusal("signatures[0].signer", JValue.CreateNull()),  Is.Null, "none");

                foreach (var epoch in new JToken[] { 4294967298, beyond, 0, "2", new JObject() })
                {
                    Assert.That(Refusal("targetEpoch",  epoch),            Is.EqualTo("Invalid sourceEpoch / targetEpoch in checkpoint evidence record!"), epoch.ToString());
                    Assert.That(Refusal("sourceEpoch",  epoch),            Is.EqualTo("Invalid sourceEpoch / targetEpoch in checkpoint evidence record!"), epoch.ToString());
                }

                Assert.That(Refusal("sourceEpoch",      3),                Is.EqualTo("Invalid sourceEpoch / targetEpoch in checkpoint evidence record!"));
                Assert.That(Refusal("sequence",         beyond),           Is.EqualTo("Invalid sequence in checkpoint evidence record!"));
                Assert.That(Refusal("checkpoints[0].sequence",  beyond),   Is.EqualTo("Invalid fields on checkpoint evidence entry 0!"));
                Assert.That(Refusal("archiveTree['@size']",     beyond),   Is.EqualTo("Invalid archiveTree in checkpoint evidence record!"));

                foreach (var value in new JToken[] { 5, true, new JObject(), new JArray("x") })
                {
                    Assert.That(Refusal("roamingNetworkId",                     value),  Is.EqualTo("Invalid roamingNetworkId in checkpoint evidence record!"),              value.ToString());
                    Assert.That(Refusal("hashAlgorithm",                        value),  Is.EqualTo("Checkpoint evidence record hashAlgorithm must be sha384 or sha512!"),   value.ToString());
                    Assert.That(Refusal("checkpoints[0].fullCheckpointDigest",  value),  Is.EqualTo("Invalid fields on checkpoint evidence entry 0!"),                       value.ToString());

                    foreach (var property in new[] { "algorithm", "keyId", "role", "signer", "signedAt", "value" })
                        Assert.That(Refusal($"signatures[0].{property}",        value),  Is.EqualTo("Invalid signature fields on checkpoint evidence record!"),  $"{property}: {value}");
                }

                foreach (var path in record.DescendantsAndSelf().Where(token => token is JValue).Select(token => token.Path).ToArray())
                    foreach (var value in new JToken[] { 5, true, new JObject(), new JArray(), JValue.CreateNull(), beyond })
                        Assert.That(() => Refusal(path, value),            Throws.Nothing, $"{path}: {value}");

            }

        }

        [Test]
        public void A_record_naming_classical_algorithms_only_is_refused()
        {

            var scenario = NewScenario();
            var record   = Record(scenario, [ "Ed25519" ], [ scenario.AlphaEd, scenario.BetaEd ]);

            Assert.That(CheckpointEvidenceRecord.TryParse(record, out var parsed, out var error), Is.False);
            Assert.That(parsed, Is.Null);
            Assert.That(error,  Is.EqualTo("Checkpoint evidence record signatureAlgorithms must name a post-quantum algorithm (ML-DSA-44, ML-DSA-44-Ed25519, ML-DSA-65, ML-DSA-87)!"));

        }

        [Test]
        public void Classical_signatures_of_the_operator_do_not_count_by_default()
        {

            var scenario = NewScenario();
            var record   = Record(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.AlphaEd, scenario.BetaEd ]);

            Assert.That(Verify(scenario, record, new CheckpointEvidencePolicy(), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Checkpoint evidence record carries 0 RNO holder signature(s), requiring 2!"));

        }

        [Test]
        public void A_post_quantum_quorum_counts_and_classical_signatures_beside_it_are_passed_over()
        {

            var scenario = NewScenario();
            var record   = Record(scenario,
                                  [ "Ed25519", "ML-DSA-65" ],
                                  [ scenario.AlphaPQ, scenario.BetaPQ, scenario.AlphaEd, scenario.BetaEd, scenario.WitnessPQ, scenario.WitnessEd ]);

            Assert.That(Verify(scenario, record, new CheckpointEvidencePolicy(Witnesses: scenario.Witnesses, RequiredWitnesses: 1), out var verified, out var error),
                        Is.True, error);
            Assert.That(verified!.SignedByHolders, Has.Length.EqualTo(2));
            Assert.That(verified. WitnessedBy,     Is.EqualTo(new[] { "WITNESS-1" }));

        }

        [Test]
        public void A_classical_witness_signature_does_not_count_by_default()
        {

            var scenario = NewScenario();
            var record   = Record(scenario,
                                  [ "Ed25519", "ML-DSA-65" ],
                                  [ scenario.AlphaPQ, scenario.BetaPQ, scenario.WitnessEd ]);

            Assert.That(Verify(scenario, record, new CheckpointEvidencePolicy(Witnesses: scenario.Witnesses, RequiredWitnesses: 1), out var verified, out var error),
                        Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Checkpoint evidence record is witnessed by 0 trusted witness(es), requiring 1!"));

        }

        [Test]
        public void A_verifier_may_accept_classical_algorithms_explicitly()
        {

            var scenario = NewScenario();
            var record   = Record(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.AlphaEd, scenario.BetaEd ]);

            Assert.That(Verify(scenario, record, new CheckpointEvidencePolicy(AcceptedAlgorithms: [ "Ed25519", "ML-DSA-65" ]), out var verified, out var error),
                        Is.True, error);
            Assert.That(verified!.SignedByHolders, Has.Length.EqualTo(2));

        }

        [Test]
        public void A_record_accepting_none_of_the_algorithms_of_the_verifier_is_refused()
        {

            var scenario = NewScenario();
            var record   = Record(scenario, [ "Ed25519", "ML-DSA-44" ], [ scenario.AlphaEd, scenario.BetaEd ]);

            Assert.That(Verify(scenario, record, new CheckpointEvidencePolicy(), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Checkpoint evidence record accepts none of the signature algorithms of the verifier (ML-DSA-65, ML-DSA-87)!"));

        }

    }

}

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
    /// An emergency epoch recovery is bound by the signature algorithms of the epoch it leads into: a signature that
    /// counts, of a surviving holder or of a trusted witness, in an algorithm the new epoch does not accept refuses the
    /// recovery; one that does not count is not looked at (SPECIFICATION.md, section 14.14, invariant 4).
    /// </summary>
    [TestFixture]
    public class EpochRecoveryAlgorithmTests
    {

        #region Data

        private static readonly DateTimeOffset T0       = DateTimeOffset.FromUnixTimeSeconds(Timestamp.Now.AddHours(-1).ToUnixTimeSeconds());
        private static readonly DateTimeOffset SignedAt = T0.AddMinutes(12);

        private static readonly String[] PostQuantumOnly = [ "ML-DSA-65" ];

        private sealed record Signer(String                  Id,
                                     AsymmetricKeyParameter  PrivateKey,
                                     POIPublicKey            PublicKey,
                                     COSEAlgorithm           Algorithm,
                                     DateTimeOffset?         At = null);

        private sealed record Scenario(RoamingNetworkTrustAnchor    Anchor,
                                       RoamingNetworkCheckpoint     AnchorCheckpoint,
                                       RoamingNetwork               AnchorNetwork,
                                       RoamingNetwork               RecoveryNetwork,
                                       Signer                       NewAlpha,
                                       Signer                       NewGamma,
                                       RoamingNetworkTrustAnchor    NewAnchor,
                                       IReadOnlyList<POIPublicKey>  OldIdentityKeys,
                                       Signer                       Alpha,
                                       Signer                       Witness1,
                                       Signer                       Witness2,
                                       Signer                       PQWitness1,
                                       Signer                       PQWitness2);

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
        /// Epoch 1 of a network whose operator Alpha and Beta hold Ed25519 identity keys, checkpointed and witnessed by
        /// WITNESS-1 and WITNESS-2 with Ed25519 keys; each witness holds an ML-DSA-65 key as well. Beta's key is lost, the
        /// recovery hands the operator over to Alpha and Gamma, whose new identity keys are ML-DSA-65 ones, or Ed25519
        /// ones when asked, and whose new signing keys are ML-DSA-65 ones. The anchor checkpoint is signed by both holders
        /// of the operator, or by Alpha alone. Gamma may hold a second, Ed25519 identity key certifying its signing key.
        /// The operator after the recovery may be changed further.
        /// </summary>
        private static Scenario NewScenario(Boolean           AnchorSignedByBothHolders        = true,
                                            Boolean           NewIdentityKeysInEd25519         = false,
                                            Boolean           GammaCertifiesWithAnEd25519Key   = false,
                                            Action<JObject>?  ChangeRecoveryOperator           = null)
        {

            var (alphaIdPriv, alphaIdPub) = EdKey(0x51, Holder: "Alpha");
            var (betaIdPriv,  betaIdPub)  = EdKey(0x52, Holder: "Beta");
            var (aSignPriv,   aSignPub)   = EdKey(0x53, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (bSignPriv,   bSignPub)   = EdKey(0x54, Holder: "Beta",  Usages: [ POIKeyUsages.Party ]);
            var (wit1Priv,    wit1Pub)    = EdKey(0x55);
            var (wit2Priv,    wit2Pub)    = EdKey(0x56);
            var (pqWit1Priv,  pqWit1Pub)  = MLDsaKey(0x57);
            var (pqWit2Priv,  pqWit2Pub)  = MLDsaKey(0x58);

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
                            RoamingNetworkSigningKeyCertificate.Create(alphaIdPriv, COSEAlgorithm.Ed25519, rnoId, aSignPub, T0),
                            RoamingNetworkSigningKeyCertificate.Create(betaIdPriv,  COSEAlgorithm.Ed25519, rnoId, bSignPub, T0)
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

            var rnoSignerA = new RoamingNetworkCommitSigner(aSignPriv, aSignPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);
            var rnoSignerB = new RoamingNetworkCommitSigner(bSignPriv, bSignPub.Id, COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, rnoStr);
            var witSigner1 = new RoamingNetworkCommitSigner(wit1Priv,  wit1Pub.Id,  COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-1");
            var witSigner2 = new RoamingNetworkCommitSigner(wit2Priv,  wit2Pub.Id,  COSEAlgorithm.Ed25519, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-2");

            var history = RoamingNetworkHistory.Start(network!);
            history.AttestationValidity = TimeSpan.FromHours(2);
            history.AttestationSigners  = [ rnoSignerA, rnoSignerB ];
            history.CheckpointSigners   = AnchorSignedByBothHolders
                                              ? [ rnoSignerA, rnoSignerB, witSigner1, witSigner2 ]
                                              : [ rnoSignerA,             witSigner1, witSigner2 ];
            Assert.That(history.TryAttest(out _, out var attErr, T0.AddMinutes(1)), Is.True, attErr);
            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var cpErr, CreatedAt: T0.AddMinutes(2)), Is.True, cpErr);

            // The operator after the recovery: Alpha and Gamma.
            var newIdAlgorithm             = NewIdentityKeysInEd25519 ? COSEAlgorithm.Ed25519 : COSEAlgorithm.MLDsa65;
            var (newAIdPriv,  newAIdPub)   = NewIdentityKeysInEd25519 ? EdKey(0x61, Holder: "Alpha") : MLDsaKey(0x61, Holder: "Alpha");
            var (newGIdPriv,  newGIdPub)   = NewIdentityKeysInEd25519 ? EdKey(0x62, Holder: "Gamma") : MLDsaKey(0x62, Holder: "Gamma");
            var (newG2IdPriv, newG2IdPub)  = EdKey(0x65, Holder: "Gamma");
            var (newASigPriv, newASigPub)  = MLDsaKey(0x64, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);
            var (newGSigPriv, newGSigPub)  = MLDsaKey(0x63, Holder: "Gamma", Usages: [ POIKeyUsages.Party ]);
            var newOrderedIds = (GammaCertifiesWithAnEd25519Key
                                     ? new[] { newAIdPub, newGIdPub, newG2IdPub }
                                     : new[] { newAIdPub, newGIdPub }).OrderBy(k => k.Id, StringComparer.Ordinal).ToArray();

            var newKs = RoamingNetworkKeyStatement.Create(
                            [ (newAIdPriv, newIdAlgorithm),
                              (newGIdPriv, newIdAlgorithm) ],
                            2, rnId, rnoId, newOrderedIds,
                            SignedAt, T0.AddDays(30));

            var newCerts = new[] {
                               RoamingNetworkSigningKeyCertificate.Create(newAIdPriv, newIdAlgorithm, rnoId, newASigPub, SignedAt),
                               GammaCertifiesWithAnEd25519Key
                                   ? RoamingNetworkSigningKeyCertificate.Create(newG2IdPriv, COSEAlgorithm.Ed25519, rnoId, newGSigPub, SignedAt)
                                   : RoamingNetworkSigningKeyCertificate.Create(newGIdPriv,  newIdAlgorithm,        rnoId, newGSigPub, SignedAt)
                           }.OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).ToArray();

            var newAnchor = new RoamingNetworkTrustAnchor(
                                rnId,
                                [ URL.Parse("https://poi.example.org/RNs/rn1") ],
                                newOrderedIds.GroupBy (k => k.Holder).
                                              OrderBy (g => g.Min(k => k.Id), StringComparer.Ordinal).
                                              Select  (g => (IEnumerable<String>) g.Select(k => k.Id).ToArray()),
                                2);

            var recNetJson = network!.ToJSON(IncludeETags: false);
            var recOpJson  = (JObject) recNetJson["operator"]!;
            recOpJson["identityKeys"]           = new JArray(newOrderedIds.Select(k => k.ToJSON(Embedded: true)));
            recOpJson["keyStatement"]           = newKs.ToJSON(Embedded: true);
            recOpJson["signingKeyCertificates"] = new JArray(newCerts.Select(c => c.ToJSON(Embedded: true)));
            ChangeRecoveryOperator?.Invoke(recOpJson);
            Assert.That(RoamingNetwork.TryParse(recNetJson, out var recNetwork, out var recNetErr), Is.True, recNetErr);

            return new Scenario(
                       anchor,
                       checkpoint!,
                       network!,
                       recNetwork!,
                       new Signer(rnoStr, newASigPriv, newASigPub, COSEAlgorithm.MLDsa65),
                       new Signer(rnoStr, newGSigPriv, newGSigPub, COSEAlgorithm.MLDsa65),
                       newAnchor,
                       orderedIds,
                       new Signer(alphaIdPub.Id, alphaIdPriv, alphaIdPub, COSEAlgorithm.Ed25519),
                       new Signer("WITNESS-1",   wit1Priv,    wit1Pub,    COSEAlgorithm.Ed25519),
                       new Signer("WITNESS-2",   wit2Priv,    wit2Pub,    COSEAlgorithm.Ed25519),
                       new Signer("WITNESS-1",   pqWit1Priv,  pqWit1Pub,  COSEAlgorithm.MLDsa65),
                       new Signer("WITNESS-2",   pqWit2Priv,  pqWit2Pub,  COSEAlgorithm.MLDsa65)
                   );

        }

        #endregion

        #region (private static) Recovery(...) / RecoveryDocument(...) / Policy(...)

        /// <summary>
        /// The recovery of the scenario into epoch 2 accepting the given signature algorithms, signed by the given
        /// surviving holders (their Id being their key) and witnesses, its genesis by the given new holders, by both
        /// unless given.
        /// </summary>
        private static EpochRecovery Recovery(Scenario         Scenario,
                                              String[]         EpochAlgorithms,
                                              IList<Signer>    Holders,
                                              IList<Signer>    Witnesses,
                                              IList<Signer>?   GenesisSigners   = null)
        {

            Assert.That(EpochRecovery.TryParse(RecoveryDocument(Scenario, EpochAlgorithms, Holders, Witnesses, GenesisSigners),
                                               out var recovery,
                                               out var parseErr),
                        Is.True,
                        parseErr);

            return recovery!;

        }

        /// <summary>
        /// The document of the recovery of the scenario, as Recovery(...) makes it, not yet parsed.
        /// </summary>
        private static JObject RecoveryDocument(Scenario         Scenario,
                                                String[]         EpochAlgorithms,
                                                IList<Signer>    Holders,
                                                IList<Signer>    Witnesses,
                                                IList<Signer>?   GenesisSigners   = null)
        {

            var epoch2   = new RoamingNetworkEpoch(2, new RoamingNetworkEpochProfiles(ETagHashAlgorithm.SHA512, EpochAlgorithms));
            var genesis  = RoamingNetworkCommit.Genesis(Scenario.RecoveryNetwork, epoch2);

            foreach (var signer in GenesisSigners ?? [ Scenario.NewAlpha, Scenario.NewGamma ])
                genesis = genesis.Sign(signer.PrivateKey, signer.PublicKey.Id, signer.Algorithm, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, signer.Id, SignedAt);
            var cp       = Scenario.AnchorCheckpoint;
            var anchorNa = Scenario.NewAnchor.ToJSON();
            anchorNa.Remove("@context");

            var content = new JObject(
                new JProperty("@context",         EpochRecovery.JSONLDContext),
                new JProperty("roamingNetworkId", "rn1"),
                new JProperty("abandonedEpoch",   1),
                new JProperty("newEpoch",         epoch2.ToJSON(Embedded: true)),
                new JProperty("anchorCheckpoint", new JObject(
                    new JProperty("checkpointId", cp.Id.ToString()),
                    new JProperty("sequence",     cp.Sequence),
                    new JProperty("commitId",     cp.CommitId.ToString()),
                    new JProperty("revision",     cp.Revision),
                    new JProperty("eTags",        new JArray(cp.ETags.Select(e => e.ToJSON())))
                )),
                new JProperty("newAnchor",        anchorNa),
                new JProperty("recoveryGenesis",  genesis.ToJSON()),
                new JProperty("newOperator",      Scenario.RecoveryNetwork.ToJSON(IncludeETags: false)["operator"]!.DeepClone()),
                new JProperty("reason",           "Loss of Beta's identity key"),
                new JProperty("signedAt",         SignedAt.ToISO8601()),
                new JProperty("validUntil",       T0.AddDays(7).ToISO8601())
            );

            var full = (JObject) content.DeepClone();

            full["survivingHolderSignatures"] = new JArray(
                Holders.Select(h => new JObject(
                    new JProperty("algorithm", h.Algorithm.Name),
                    new JProperty("keyId",     h.Id),
                    new JProperty("value",     Convert.ToBase64String(h.Algorithm.Sign(EpochRecovery.GetSurvivingHolderSigningBytes(content, h.Algorithm.Name, h.Id), h.PrivateKey)))
                )));

            full["witnessSignatures"] = new JArray(
                Witnesses.Select(w => {
                    var at = w.At ?? SignedAt;
                    return new JObject(
                        new JProperty("witness",   w.Id),
                        new JProperty("algorithm", w.Algorithm.Name),
                        new JProperty("keyId",     w.PublicKey.Id),
                        new JProperty("signedAt",  at.ToISO8601()),
                        new JProperty("value",     Convert.ToBase64String(w.Algorithm.Sign(EpochRecovery.GetWitnessSigningBytes(content, w.Id, w.Algorithm.Name, w.PublicKey.Id, at), w.PrivateKey)))
                    );
                }));

            return full;

        }

        /// <summary>
        /// Trusts both keys of each witness; one surviving holder required, or none, explicitly.
        /// </summary>
        private static EpochRecoveryPolicy Policy(Scenario Scenario, Boolean NoSurvivingHolders = false)

            => new (Witnesses:                 [ new RecoveryTrustedWitness("WITNESS-1", Scenario.Witness1.  PublicKey, "PTB Metrology"),
                                                 new RecoveryTrustedWitness("WITNESS-1", Scenario.PQWitness1.PublicKey, "PTB Metrology"),
                                                 new RecoveryTrustedWitness("WITNESS-2", Scenario.Witness2.  PublicKey, "ADAC Consumer"),
                                                 new RecoveryTrustedWitness("WITNESS-2", Scenario.PQWitness2.PublicKey, "ADAC Consumer") ],
                    OldIdentityKeys:           Scenario.OldIdentityKeys,
                    RequiredAnchorWitnesses:   2,
                    RequiredRecoveryWitnesses: 2,
                    RequiredSurvivingHolders:  NoSurvivingHolders ? 0 : 1,
                    AllowZeroSurvivingHolders: NoSurvivingHolders,
                    At:                        T0.AddMinutes(15));

        /// <summary>
        /// Verify the given recovery of the scenario, with the versions of its anchor checkpoint and of its genesis.
        /// </summary>
        private static Boolean Verify(EpochRecovery                                   Recovery,
                                      Scenario                                        Scenario,
                                      EpochRecoveryPolicy                             Policy,
                                      out VerifiedEpochRecovery?                      Verified,
                                      out String?                                     ErrorResponse)

            => Recovery.TryVerify(Scenario.Anchor,
                                  Scenario.AnchorCheckpoint,
                                  Policy,
                                  out Verified,
                                  out ErrorResponse,
                                  AnchorVersionJSON:    Scenario.AnchorNetwork.  ToJSON(),
                                  RecoveryVersionJSON:  Scenario.RecoveryNetwork.ToJSON());

        #endregion


        /// <summary>
        /// What is no text or no integer of the document is refused, not taken for one, nor cut to its last bits.
        /// </summary>
        [Test]
        public void A_recovery_document_is_read_as_it_is_written()
        {

            var scenario  = NewScenario();
            var document  = (JObject) POIJSON.Read(RecoveryDocument(scenario, PostQuantumOnly, [ scenario.Alpha ], [ scenario.PQWitness1, scenario.PQWitness2 ]).ToString());
            var beyond    = new JValue(System.Numerics.BigInteger.Pow(10, 20));

            String? Refusal(String Path, JToken Value)
            {
                var changed = (JObject) document.DeepClone();
                changed.SelectToken(Path)!.Replace(Value);
                return EpochRecovery.TryParse(changed, out var recovery, out var error) ? null : recovery is null ? error : "It gives a recovery as well!";
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal("abandonedEpoch",                     1),               Is.Null);
                Assert.That(Refusal("anchorCheckpoint.sequence",          Int64.MaxValue),  Is.Null);

                foreach (var epoch in new JToken[] { 4294967297, 4294967295, 0, -4294967295, beyond, "1", 1.0, true })
                    Assert.That(Refusal("abandonedEpoch",                 epoch),           Is.EqualTo("Invalid abandonedEpoch in epoch recovery document!"), epoch.ToString());

                Assert.That(Refusal("abandonedEpoch",                     4294967294),      Is.EqualTo("Epoch recovery newEpoch must equal abandonedEpoch + 1!"));

                foreach (var number in new[] { "sequence", "revision" })
                    foreach (var value in new JToken[] { beyond, -1, "1", new JObject() })
                        Assert.That(Refusal($"anchorCheckpoint.{number}", value),           Is.EqualTo("Invalid anchorCheckpoint fields in epoch recovery document!"), number);

                foreach (var value in new JToken[] { 5, true, new JObject(new JProperty("en", "Loss")), new JArray("Loss"), beyond })
                {
                    Assert.That(Refusal("reason",                                  value),  Is.EqualTo("Epoch recovery reason must be a non-empty trimmed string!"),  value.ToString());
                    Assert.That(Refusal("roamingNetworkId",                        value),  Is.EqualTo("Invalid roamingNetworkId in epoch recovery document!"),       value.ToString());
                    Assert.That(Refusal("anchorCheckpoint.checkpointId",           value),  Is.EqualTo("Invalid anchorCheckpoint fields in epoch recovery document!"),  value.ToString());
                    Assert.That(Refusal("anchorCheckpoint.commitId",               value),  Is.EqualTo("Invalid anchorCheckpoint fields in epoch recovery document!"),  value.ToString());

                    foreach (var property in new[] { "witness", "algorithm", "keyId", "signedAt", "value" })
                        Assert.That(Refusal($"witnessSignatures[1].{property}",    value),  Is.EqualTo("Invalid or duplicate recovery witness signature!"),  $"{property}: {value}");

                    foreach (var property in new[] { "algorithm", "keyId", "value" })
                        Assert.That(Refusal($"survivingHolderSignatures[0].{property}",  value),  Is.EqualTo("Invalid or duplicate surviving holder signature!"),  $"{property}: {value}");
                }

                // Also of what is embedded: refused or taken, but never thrown.
                foreach (var path in document.DescendantsAndSelf().Where(token => token is JValue).Select(token => token.Path).ToArray())
                    foreach (var value in new JToken[] { 5, true, new JObject(), new JArray(), JValue.CreateNull(), beyond })
                        Assert.That(() => Refusal(path, value),                             Throws.Nothing, $"{path}: {value}");

            }

        }

        [Test]
        public void A_surviving_holder_signing_in_an_algorithm_the_new_epoch_does_not_accept_refuses_the_recovery()
        {

            var scenario = NewScenario();
            var recovery = Recovery(scenario, PostQuantumOnly, [ scenario.Alpha ], [ scenario.PQWitness1, scenario.PQWitness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Surviving holder signature algorithm 'Ed25519' is not permitted by newEpoch!"));

        }

        [Test]
        public void A_witness_signing_in_an_algorithm_the_new_epoch_does_not_accept_refuses_the_recovery()
        {

            var scenario = NewScenario();
            var recovery = Recovery(scenario, PostQuantumOnly, [], [ scenario.PQWitness1, scenario.Witness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario, NoSurvivingHolders: true), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Recovery witness signature algorithm 'Ed25519' is not permitted by newEpoch!"));

        }

        [Test]
        public void Signatures_that_do_not_count_are_not_refused_for_their_algorithm()
        {

            var scenario = NewScenario();
            var (strangerPriv,   strangerPub)   = EdKey(0x71, Holder: "Stranger");
            var (unknownWitPriv, unknownWitPub) = EdKey(0x72);

            var recovery = Recovery(scenario,
                                    PostQuantumOnly,
                                    // A key the pre-loss trust anchor does not name.
                                    [ new Signer(strangerPub.Id, strangerPriv, strangerPub, COSEAlgorithm.Ed25519) ],
                                    [ scenario.PQWitness1,
                                      scenario.PQWitness2,
                                      // A witness not trusted here, and a trusted one signing before the recovery.
                                      new Signer("WITNESS-9", unknownWitPriv, unknownWitPub, COSEAlgorithm.Ed25519),
                                      scenario.Witness2 with { At = SignedAt.AddMinutes(-1) } ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario, NoSurvivingHolders: true), out var verified, out var error), Is.True, error);
            Assert.That(verified!.SignedBySurvivingHolderIndices, Is.Empty);
            Assert.That(verified. SignedByWitnesses,              Is.EqualTo(new[] { "WITNESS-1", "WITNESS-2" }));

        }

        /// <summary>
        /// A recovery is verified at the time the verifier gives, which its signedAt ... validUntil must enclose
        /// (SPECIFICATION.md 14.14, invariant 1).
        /// </summary>
        [Test]
        public void A_recovery_is_verified_only_between_its_signedAt_and_its_validUntil()
        {

            var scenario = NewScenario();
            var recovery = Recovery(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.PQWitness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario) with { At = recovery.SignedAt   }, out _, out var error), Is.True, error);
            Assert.That(Verify(recovery, scenario, Policy(scenario) with { At = recovery.ValidUntil }, out _, out error),     Is.True, error);

            foreach (var at in new[] { recovery.SignedAt.AddMilliseconds(-1), recovery.ValidUntil.AddMilliseconds(1) })
            {
                Assert.That(Verify(recovery, scenario, Policy(scenario) with { At = at }, out var verified, out error), Is.False);
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(verified, Is.Null);
                    Assert.That(error,    Is.EqualTo("Epoch recovery ceremony is not valid at the evaluation timestamp!"));
                }
            }

        }

        [Test]
        public void A_new_epoch_accepting_the_algorithm_of_the_old_identity_keys_counts_its_surviving_holders()
        {

            var scenario = NewScenario();
            var recovery = Recovery(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.PQWitness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.True, error);
            Assert.That(verified!.SignedBySurvivingHolderIndices, Has.Length.EqualTo(1));
            Assert.That(verified. SignedByWitnesses,              Is.EqualTo(new[] { "WITNESS-1", "WITNESS-2" }));

        }


        #region The operator's quorum at the anchor checkpoint and at the recovery genesis (SPECIFICATION.md 14.14, invariants 2 and 3)

        [Test]
        public void A_recovery_without_the_versions_of_its_anchor_and_its_genesis_is_refused()
        {

            var scenario = NewScenario();
            var recovery = Recovery(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.Witness2 ]);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(recovery.TryVerify(scenario.Anchor, scenario.AnchorCheckpoint, Policy(scenario), out var verified, out var error),  Is.False);
                Assert.That(verified,  Is.Null);
                Assert.That(error,     Is.EqualTo("Epoch recovery requires both anchorVersion and recoveryVersion!"));
                Assert.That(recovery.TryVerify(scenario.Anchor, scenario.AnchorCheckpoint, Policy(scenario), out _, out error, AnchorVersionJSON: scenario.AnchorNetwork.ToJSON()),  Is.False);
                Assert.That(error,     Is.EqualTo("Epoch recovery requires both anchorVersion and recoveryVersion!"));
            }

        }

        [Test]
        public void A_recovery_changing_more_of_the_operator_than_its_keys_is_refused()
        {

            // Rotated: the identity keys, the key statement and the signing key certificates of the operator.
            var rotated  = NewScenario();

            // Changed besides: the homepage of the operator.
            var changed  = NewScenario(ChangeRecoveryOperator: networkOperator => networkOperator["homepage"] = "https://another.example.org");

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Verify(Recovery(rotated, [ "Ed25519", "ML-DSA-65" ], [ rotated.Alpha ], [ rotated.Witness1, rotated.Witness2 ]),
                                   rotated, Policy(rotated), out var verified, out var rotatedError),  Is.True, rotatedError);
                Assert.That(verified,  Is.Not.Null);

                Assert.That(Verify(Recovery(changed, [ "Ed25519", "ML-DSA-65" ], [ changed.Alpha ], [ changed.Witness1, changed.Witness2 ]),
                                   changed, Policy(changed), out var refused, out var error),  Is.False);
                Assert.That(refused,   Is.Null);
                Assert.That(error,     Is.EqualTo("RecoveryVersion alters non-operator network infrastructure relative to AnchorVersion!"));

            }

        }

        [Test]
        public void An_anchor_checkpoint_without_the_quorum_of_the_operator_is_refused_however_witnessed()
        {

            // Witnessed by both witnesses, but signed by Alpha alone of the two holders the operator asks for.
            var scenario = NewScenario(AnchorSignedByBothHolders: false);
            var recovery = Recovery(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.Witness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo("Anchor checkpoint carries roamingNetworkOperator signatures of 1 holder(s) of the pre-loss trust anchor, requiring 2!"));

        }

        [Test]
        public void A_recovery_genesis_without_the_quorum_of_the_new_anchor_is_refused()
        {

            var scenario = NewScenario();

            using (Assert.EnterMultipleScope())
            {

                foreach (var signers in new Signer[][] { [], [ scenario.NewGamma ] })
                {
                    var recovery = Recovery(scenario, [ "Ed25519", "ML-DSA-65" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.Witness2 ], signers);

                    Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.False);
                    Assert.That(verified, Is.Null);
                    Assert.That(error,    Is.EqualTo($"Recovery genesis carries roamingNetworkOperator signatures of {signers.Length} holder(s) of newAnchor, requiring 2!"));
                }

            }

        }

        [Test]
        public void An_invalid_operator_signature_of_the_recovery_genesis_refuses_the_recovery()
        {

            var scenario = NewScenario();
            var (strangerPriv, strangerPub) = MLDsaKey(0x73, Holder: "Alpha", Usages: [ POIKeyUsages.Party ]);

            // Both new holders, and a key the new operator does not certify.
            var recovery = Recovery(scenario,
                                    [ "Ed25519", "ML-DSA-65" ],
                                    [ scenario.Alpha ],
                                    [ scenario.Witness1, scenario.Witness2 ],
                                    [ scenario.NewAlpha, scenario.NewGamma, new Signer("DE*RNO", strangerPriv, strangerPub, COSEAlgorithm.MLDsa65) ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Is.EqualTo($"Invalid roamingNetworkOperator signature of the recovery genesis by '{strangerPub.Id}': its key '{strangerPub.Id}' is not certified by the operator!"));

        }

        [Test]
        public void A_recovery_genesis_signed_in_an_algorithm_the_new_epoch_does_not_accept_refuses_the_recovery()
        {

            var scenario = NewScenario(NewIdentityKeysInEd25519: true);
            var recovery = Recovery(scenario, [ "Ed25519" ], [ scenario.Alpha ], [ scenario.Witness1, scenario.Witness2 ]);

            Assert.That(Verify(recovery, scenario, Policy(scenario), out var verified, out var error), Is.False);
            Assert.That(verified, Is.Null);
            Assert.That(error,    Does.StartWith("Invalid roamingNetworkOperator signature of the recovery genesis by '").
                                  And.EndWith("': its algorithm 'ML-DSA-65' is not permitted by newEpoch!"));

        }

        [Test]
        public void A_key_statement_of_the_new_operator_signed_in_an_algorithm_the_new_epoch_does_not_accept_refuses_the_recovery()
        {

            var scenario = NewScenario(NewIdentityKeysInEd25519: true);
            var document = RecoveryDocument(scenario, PostQuantumOnly, [ scenario.Alpha ], [ scenario.PQWitness1, scenario.PQWitness2 ]);

            Assert.That(EpochRecovery.TryParse(document, out var recovery, out var error), Is.False);
            Assert.That(recovery, Is.Null);
            Assert.That(error,    Is.EqualTo("Epoch recovery newOperator keyStatement signature algorithm 'Ed25519' is not permitted by newEpoch!"));

        }

        [Test]
        public void A_signing_key_certificate_of_the_new_operator_signed_in_an_algorithm_the_new_epoch_does_not_accept_refuses_the_recovery()
        {

            var scenario = NewScenario(GammaCertifiesWithAnEd25519Key: true);
            var document = RecoveryDocument(scenario, PostQuantumOnly, [ scenario.Alpha ], [ scenario.PQWitness1, scenario.PQWitness2 ]);

            Assert.That(EpochRecovery.TryParse(document, out var recovery, out var error), Is.False);
            Assert.That(recovery, Is.Null);
            Assert.That(error,    Is.EqualTo($"Epoch recovery newOperator certificate of the signing key '{scenario.NewGamma.PublicKey.Id}' algorithm 'Ed25519' is not permitted by newEpoch!"));

        }

        #endregion

    }

}

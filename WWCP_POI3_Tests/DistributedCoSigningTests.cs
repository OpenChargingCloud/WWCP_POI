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
    /// Distributed co-signing of pending change sets, signed withdrawals, and candidate RNO key statements across
    /// multiple shareholder hubs (SPECIFICATION.md, section 4.2).
    /// </summary>
    [TestFixture]
    public class DistributedCoSigningTests
    {

        #region Data

        private static readonly DateTimeOffset T0 = Timestamp.Now.AddMinutes(-5);

        private sealed class HubNode : IAsyncDisposable
        {

            public String                     Name        { get; }
            public HTTPServer                 HTTPServer  { get; }
            public POI_API                    API         { get; }
            public RoamingNetworkHistory      History     { get; }
            public List<RoamingNetworkPeer>   Peers       { get; } = [];

            public Uri WebSocketURI
                => new ($"ws://127.0.0.1:{HTTPServer.TCPPort}/RNs/{History.RoamingNetworkId}/history/ws");

            public Uri HistoryHTTPURI
                => new ($"http://127.0.0.1:{HTTPServer.TCPPort}/RNs/{History.RoamingNetworkId}/history/");

            public HubNode(String                 Name,
                           RoamingNetworkHistory  History)
            {

                this.Name        = Name;
                this.History     = History;
                this.HTTPServer  = new HTTPServer(
                                       IPAddress:  IPv4Address.Localhost,
                                       TCPPort:    IPPort.Zero,
                                       AutoStart:  true
                                   );

                this.API         = new POI_API(HTTPServer) {
                                       AuthorizeChangeSetSubmission  = (_, _) => true,
                                       AuthorizeCommitPush           = (_, _) => true,
                                       AuthorizeStatusPush           = (_, _, _) => true
                                   };

                this.API.AddRoamingNetworkHistory(History);

            }

            public async Task<RoamingNetworkPeer> ConnectToAsync(HubNode                         Other,
                                                                 RoamingNetworkTrustAnchor       TrustAnchor,
                                                                 Boolean                         PushCommits             = true,
                                                                 VerifyCommitSignatureDelegate?  VerifyCommitSignature   = null)
            {

                var peer = new RoamingNetworkPeer(
                               Other.WebSocketURI,
                               History,
                               new RoamingNetworkPeerOptions {
                                   TrustAnchor          = TrustAnchor,
                                   PushCommits          = PushCommits,
                                   FollowKeyStatements  = chain => RoamingNetworkKeyStatement.TryVerifyChain(
                                                                       chain,
                                                                       TrustAnchor.Holders,
                                                                       out var verified,
                                                                       out _,
                                                                       out _,
                                                                       TrustAnchor.MinConsensus,
                                                                       Timestamp.Now)
                                                                           ? new RoamingNetworkTrustAnchor(
                                                                                 TrustAnchor.Id,
                                                                                 TrustAnchor.URLs,
                                                                                 verified.Holders,
                                                                                 verified.MinConsensus)
                                                                           : TrustAnchor,
                                   VerifyCommitSignature  = VerifyCommitSignature,
                                   MinReconnectDelay    = TimeSpan.FromMilliseconds(40),
                                   MaxReconnectDelay    = TimeSpan.FromMilliseconds(150)
                               }
                           );

                Peers.Add(peer);

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await peer.StartAsync(timeout.Token);

                return peer;

            }

            public async ValueTask StopServerAsync()
            {
                foreach (var peer in Peers)
                    await peer.DisposeAsync();
                Peers.Clear();

                await HTTPServer.DisposeAsync();
                await API.DisposeAsync();
            }

            public async ValueTask DisposeAsync()
                => await StopServerAsync();

        }

        #endregion

        #region Helpers

        private static (ECPrivateKeyParameters Private, POIPublicKey Public) HolderKey(RoamingNetwork_Id  NetworkId,
                                                                                       String             Holder,
                                                                                       POIKeyKind         Kind)

            => TestParties.QuorumKey(NetworkId, Holder, Kind);

        private static RoamingNetwork BuildQuorumNetwork(Byte             MinConsensus,
                                                         DateTimeOffset   SignedAt,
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

            return RoamingNetwork.Parse(json);

        }

        private static RoamingNetworkHistory StartAttestedHistory(RoamingNetwork  Network,
                                                                  params String[] Holders)
        {

            var history = RoamingNetworkHistory.Start(RoamingNetwork.Parse(Network.ToJSON(IncludeETags: false)));

            history.AttestationSigners = [ .. Holders.Select(holder => new RoamingNetworkCommitSigner(
                                                                           HolderKey(Network.Id, holder, POIKeyKind.Signing).Private,
                                                                           HolderKey(Network.Id, holder, POIKeyKind.Signing).Public.Id,
                                                                           COSEAlgorithm.ES256,
                                                                           RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                                                                           holder)) ];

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
                                                             POIKeyKind               Kind,
                                                             params String[]          Holders)
        {

            foreach (var holder in Holders)
            {
                var (privateKey, publicKey) = HolderKey(NetworkId, holder, Kind);
                ChangeSet = ChangeSet.Sign(privateKey,
                                           publicKey.Id,
                                           Kind == POIKeyKind.Signing ? COSEAlgorithm.ES256 : COSEAlgorithm.ES512);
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

        #endregion


        #region Three_shareholder_hubs_co_sign_even_when_the_originating_hub_goes_offline()

        [Test]
        public async Task Three_shareholder_hubs_co_sign_even_when_the_originating_hub_goes_offline()
        {

            var network  = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var anchor   = AnchorOf(network);

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubC = new HubNode("Gamma", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));

            // Mesh: B <-> A and C <-> B, so A reaches C over B and B reaches C without A.
            await hubB.ConnectToAsync(hubA, anchor);
            await hubC.ConnectToAsync(hubB, anchor);

            var newOperatorId  = ChargingStationOperator_Id.Parse("DE*NEW");
            var onboarding     = hubA.History.Head.RoamingNetwork.CreateChangeSet(
                                     [ RoamingNetworkChange.Add(new ChargingStationOperator(
                                                                    newOperatorId,
                                                                    Name:     I18NString.Create(Languages.en, "New Charge GmbH"),
                                                                    Created:  T0.AddMinutes(1)
                                                                ).WithKeys()) ],
                                     CreatedAt: T0.AddMinutes(1)
                                 ).ProvenByNewIdentityKeys();

            // Alpha co-signs on Hub A: 1 of 2 RNO holders -> Pending.
            var alphaResult = hubA.History.CoSign(SignByHolders(onboarding, network.Id, POIKeyKind.Signing, "Alpha"));

            Assert.That(alphaResult.Status, Is.EqualTo(RoamingNetworkCoSigningStatus.Pending), alphaResult.ErrorResponse);

            // Replicates across Hub B and Hub C.
            Assert.That(await Eventually(() => hubB.History.PendingChangeSets.Count == 1 &&
                                               hubC.History.PendingChangeSets.Count == 1),
                        Is.True,
                        "The pending change set did not replicate to Hub B and Hub C.");

            // Hub A goes completely offline!
            await hubA.StopServerAsync();

            // Beta adds the second quorum signature on Hub B while Hub A is unreachable.
            var betaSignatures = SignByHolders(onboarding, network.Id, POIKeyKind.Signing, "Beta").
                                     Signatures.
                                     Where(sig => sig.KeyId == HolderKey(network.Id, "Beta", POIKeyKind.Signing).Public.Id);

            var betaResult = hubB.History.AddPendingSignatures(onboarding.Id, betaSignatures);

            Assert.That(betaResult.Status, Is.EqualTo(RoamingNetworkCoSigningStatus.Committed), betaResult.ErrorResponse);

            // Hub C receives the committed change set from Hub B and clears its pending queue.
            Assert.That(await Eventually(() => hubC.History.Head.Commit.Id == hubB.History.Head.Commit.Id &&
                                               hubC.History.PendingChangeSets.Count == 0),
                        Is.True,
                        "Hub C did not converge on the commit made on Hub B while Hub A was offline.");

            // When Hub A's history reconnects to Hub B, it catches up to the same commit and drops the pending entry.
            await using var reconnectedPeer = new RoamingNetworkPeer(
                                                  hubB.WebSocketURI,
                                                  hubA.History,
                                                  new RoamingNetworkPeerOptions {
                                                      TrustAnchor        = anchor,
                                                      MinReconnectDelay  = TimeSpan.FromMilliseconds(40),
                                                      MaxReconnectDelay  = TimeSpan.FromMilliseconds(150)
                                                  }
                                              );

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await reconnectedPeer.StartAsync(timeout.Token);

            Assert.That(await Eventually(() => hubA.History.Head.Commit.Id == hubB.History.Head.Commit.Id &&
                                               hubA.History.PendingChangeSets.Count == 0),
                        Is.True,
                        "Hub A did not catch up and clear its pending change set upon reconnecting.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(hubA.History.Head.RoamingNetwork.GetChargingStationOperatorById(newOperatorId),  Is.Not.Null);
                Assert.That(hubB.History.Head.RoamingNetwork.GetChargingStationOperatorById(newOperatorId),  Is.Not.Null);
                Assert.That(hubC.History.Head.RoamingNetwork.GetChargingStationOperatorById(newOperatorId),  Is.Not.Null);
            }

        }

        #endregion

        #region A_change_set_committed_at_two_hubs_at_once_ends_up_signed_by_both_hubs(ConnectedBefore)

        /// <summary>
        /// Verifies commit signatures with the signing keys the roaming network operator certifies in the version of the commit.
        /// </summary>
        private static readonly VerifyCommitSignatureDelegate VerifyByCertifiedKeys = (commit, version, signature) =>
            version.Operator?.SigningKeyCertificates.FirstOrDefault(certificate => certificate.SigningKey.Id == signature.KeyId) is RoamingNetworkSigningKeyCertificate certificate &&
            commit.VerifySignature(signature, certificate.SigningKey.Key, certificate.SigningKey.Id, out _);

        /// <summary>
        /// Let the given hub sign its commits with the signing key of its holder, and take commit signatures of the holders.
        /// </summary>
        private static void SignsAsHolder(HubNode         Hub,
                                          RoamingNetwork  Network)
        {
            Hub.History.Signers               = [ new RoamingNetworkCommitSigner(HolderKey(Network.Id, Hub.Name, POIKeyKind.Signing).Private,
                                                                                 HolderKey(Network.Id, Hub.Name, POIKeyKind.Signing).Public.Id,
                                                                                 COSEAlgorithm.ES256,
                                                                                 RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                                                                                 Hub.Name) ];
            Hub.API.VerifyCommitSignature     = VerifyByCertifiedKeys;
            Hub.API.AuthorizeCommitSignature  = (_, _, signature) => signature.Role == RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator;
        }

        /// <summary>
        /// A change set of the given version signed by the given holders, in their order.
        /// </summary>
        private static RoamingNetworkChangeSet ChangeSetSignedBy(RoamingNetwork   Version,
                                                                 params String[]  Holders)

            => SignByHolders(
                   Version.CreateChangeSet(
                       [ RoamingNetworkChange.UpdateProperty(Version, "dataSource", null, "https://rno.example/at-both") ],
                       CreatedAt: T0.AddMinutes(1)
                   ),
                   Version.Id,
                   POIKeyKind.Signing,
                   Holders
               );

        /// <summary>
        /// A change set of the given version signed by the holders Alpha and Beta.
        /// </summary>
        private static RoamingNetworkChangeSet SignedByAlphaAndBeta(RoamingNetwork Version)

            => ChangeSetSignedBy(Version, "Alpha", "Beta");

        /// <summary>
        /// The identifications of the keys the given commit is signed with at the given hub, ordered.
        /// </summary>
        private static String[] SignedAt(HubNode                  Hub,
                                         RoamingNetworkCommit_Id  CommitId)

            => Hub.History.TryGetCommit(CommitId, out var commit)
                   ? [ .. commit.Signatures.Select(signature => signature.KeyId).Order(StringComparer.Ordinal) ]
                   : [];

        /// <summary>
        /// The same change set, signed by both holders the quorum asks for, is committed at the hubs of both at once, e.g.
        /// one taking the last signature from the other's pending change set and the other committing it itself: one
        /// commit, as signatures are not part of its identification, signed at each hub by that hub alone. Whether the
        /// hubs were connected then or connect afterwards, each ends up holding the commit with the signatures of both:
        /// a commit held already brings the signatures it has in addition, also where it comes back from the hub that
        /// was told of it. The signatures of the change set may come in another order at each hub: a commit signature
        /// covers them in their order, so once gathered they are committed in one, after the first one.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public async Task A_change_set_committed_at_two_hubs_at_once_ends_up_signed_by_both_hubs(Boolean ConnectedBefore)
        {

            // All three holders sign: the hubs of two of them commit it.
            var network  = BuildQuorumNetwork(3, T0, "Alpha", "Beta", "Gamma");
            var anchor   = AnchorOf(network);

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));

            SignsAsHolder(hubA, network);
            SignsAsHolder(hubB, network);

            var alphaKeyId  = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var betaKeyId   = HolderKey(network.Id, "Beta",  POIKeyKind.Signing).Public.Id;

            if (ConnectedBefore)
                await hubB.ConnectToAsync(hubA, anchor, VerifyCommitSignature: VerifyByCertifiedKeys);

            var changeSet   = ChangeSetSignedBy(hubA.History.Head.RoamingNetwork, "Alpha", "Beta", "Gamma");

            // Co-signed at both, given to be signed by Alpha, its other signatures gathered at each hub in another order:
            // Beta's and Gamma's here, Gamma's and Beta's there. Connected, a hub may hold the commit of the other one
            // already, or its signatures waiting there, and commit or sign that one.
            RoamingNetworkCoSigningResult Gathered(HubNode Hub, params Int32[] Order)
            {

                RoamingNetworkCoSigningResult? result = null;

                foreach (var index in Order)
                {

                    result = Hub.History.CoSign(changeSet.WithSignatures([ changeSet.Signatures[index] ]));

                    if (ConnectedBefore && result.IsCommitted)
                        return result;

                    if (index != Order[^1])
                        Assert.That(result.Status, Is.EqualTo(RoamingNetworkCoSigningStatus.Pending), result.ErrorResponse);

                }

                return result!;

            }

            var atA         = Gathered(hubA, 0, 1, 2);
            var atB         = Gathered(hubB, 0, 2, 1);

            Assert.That(atA.IsCommitted, Is.True, atA.ErrorResponse);
            Assert.That(atB.IsCommitted, Is.True, atB.ErrorResponse);

            var commitId    = atA.Commit!.Id;

            if (!ConnectedBefore)
                await hubB.ConnectToAsync(hubA, anchor, VerifyCommitSignature: VerifyByCertifiedKeys);

            var both        = new[] { alphaKeyId, betaKeyId }.Order(StringComparer.Ordinal).ToArray();
            var together    = await Eventually(() => SignedAt(hubA, commitId).SequenceEqual(both) && SignedAt(hubB, commitId).SequenceEqual(both));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(atB.Commit!.Id,   Is.EqualTo(commitId), "not one commit");
                Assert.That(together,         Is.True, $"Alpha holds [{String.Join(", ", SignedAt(hubA, commitId))}], Beta [{String.Join(", ", SignedAt(hubB, commitId))}]; Alpha's key {alphaKeyId}, Beta's {betaKeyId}");
            }

        }

        #endregion

        #region A_change_set_committed_at_a_hub_holding_its_commit_already_is_signed_there_as_well()

        /// <summary>
        /// A hub committing a change set whose commit it took from another hub already, as that one committed it first,
        /// signs that commit as it would have signed its own (AlreadyCommitted), and the new signature goes to the other
        /// hub, which the commit came from.
        /// </summary>
        [Test]
        public async Task A_change_set_committed_at_a_hub_holding_its_commit_already_is_signed_there_as_well()
        {

            var network  = BuildQuorumNetwork(2, T0, "Alpha", "Beta");
            var anchor   = AnchorOf(network);

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(network, "Alpha", "Beta"));

            SignsAsHolder(hubA, network);
            SignsAsHolder(hubB, network);

            var alphaKeyId  = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var betaKeyId   = HolderKey(network.Id, "Beta",  POIKeyKind.Signing).Public.Id;

            await hubB.ConnectToAsync(hubA, anchor, VerifyCommitSignature: VerifyByCertifiedKeys);

            var changeSet   = SignedByAlphaAndBeta(hubA.History.Head.RoamingNetwork);
            var atA         = hubA.History.Commit(changeSet);

            Assert.That(atA.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), atA.ErrorResponse);

            var commitId    = atA.Commit!.Id;

            Assert.That(await Eventually(() => SignedAt(hubB, commitId).SequenceEqual([ alphaKeyId ])), Is.True, "Beta took the commit of Alpha");

            var atB         = hubB.History.Commit(changeSet);
            var both        = new[] { alphaKeyId, betaKeyId }.Order(StringComparer.Ordinal).ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(atB.Status,                                                                  Is.EqualTo(RoamingNetworkCommitStatus.AlreadyCommitted), atB.ErrorResponse);
                Assert.That(atB.Commit!.Id,                                                              Is.EqualTo(commitId));
                Assert.That(atB.Commit.Signatures.Select(signature => signature.KeyId).Order(StringComparer.Ordinal), Is.EqualTo(both), "signed at Beta as well");
                Assert.That(SignedAt(hubB, commitId),                                                    Is.EqualTo(both), "held so at Beta");
                Assert.That(await Eventually(() => SignedAt(hubA, commitId).SequenceEqual(both)),        Is.True, $"Alpha holds [{String.Join(", ", SignedAt(hubA, commitId))}]");
            }

            // Committed again: nothing more to sign.
            Assert.That(hubB.History.Commit(changeSet).Commit!.Signatures, Has.Length.EqualTo(2));

        }

        #endregion

        #region Commits of one change set with other signatures (commitSignature/v2)

        /// <summary>
        /// The signer of the given holder, signing commits with its signing key in the role of the roaming network operator.
        /// </summary>
        private static RoamingNetworkCommitSigner HolderSigner(RoamingNetwork  Network,
                                                               String          Holder)

            => new (HolderKey(Network.Id, Holder, POIKeyKind.Signing).Private,
                    HolderKey(Network.Id, Holder, POIKeyKind.Signing).Public.Id,
                    COSEAlgorithm.ES256,
                    RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                    Holder);

        /// <summary>
        /// The key identifications of the signatures of the change set of the given commit at the given history, ordered.
        /// </summary>
        private static String[] ChangeSetSignedAt(RoamingNetworkHistory    History,
                                                  RoamingNetworkCommit_Id  CommitId)

            => History.TryGetCommit(CommitId, out var commit)
                   ? [ .. (commit.ChangeSet?.Signatures ?? []).Select(signature => signature.KeyId).Order(StringComparer.Ordinal) ]
                   : [];

        /// <summary>
        /// The key identifications of the signatures of the change set the signature of the given key covers, as it names them.
        /// </summary>
        private static String[] NamedBy(RoamingNetworkCommit  Commit,
                                        String                KeyId)

            => [ .. Commit.Signatures.Single(signature => signature.KeyId == KeyId).ChangeSetSignatures ?? [] ];

        /// <summary>
        /// A change set of a quorum of two of three holders, committed at one server with the signatures of Alpha and Beta
        /// and at another one with those of Alpha and Gamma: one commit, as signatures are not part of its identification,
        /// whose signature at each server names the signatures of the change set it covers (commitSignature/v2). Each
        /// server taking the commit of the other one takes the signatures of its change set it lacks, and then the
        /// signature of the other server, checked against the ones it names: both end up with the commit signed by the
        /// signatures of its change set of all three holders and by both servers, also read again from their store
        /// (SPECIFICATION.md, section 5.4).
        /// </summary>
        [Test]
        public void Commits_of_one_change_set_with_other_signatures_are_held_with_all_of_them()
        {

            var network    = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var atAlpha    = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");
            var atBeta     = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");
            var store      = new RoamingNetworkHistoryMemoryStore();

            atAlpha.AttachStore(store);
            atAlpha.Signers = [ HolderSigner(network, "Alpha") ];
            atBeta. Signers = [ HolderSigner(network, "Beta")  ];

            var alpha      = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var beta       = HolderKey(network.Id, "Beta",  POIKeyKind.Signing).Public.Id;
            var gamma      = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Public.Id;

            var changeSet  = ChangeSetSignedBy(atAlpha.Head.RoamingNetwork, "Alpha", "Beta", "Gamma");
            var byAB       = atAlpha.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[1] ]));
            var byAG       = atBeta. Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[2] ]));

            Assert.That(byAB.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), byAB.ErrorResponse);
            Assert.That(byAG.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), byAG.ErrorResponse);

            var commitId   = byAB.Commit!.Id;
            var all        = new[] { alpha, beta, gamma }.Order(StringComparer.Ordinal).ToArray();
            var servers    = new[] { alpha, beta }.Order(StringComparer.Ordinal).ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(byAG.Commit!.Id,              Is.EqualTo(commitId), "not one commit");
                Assert.That(NamedBy(byAB.Commit, alpha),  Is.EqualTo(new[] { alpha, beta  }));
                Assert.That(NamedBy(byAG.Commit, beta),   Is.EqualTo(new[] { alpha, gamma }));
            }

            // Each takes the commit of the other: the signatures of its change set first, then the commit signature naming them.
            Assert.That(atAlpha.TryAppend(byAG.Commit, out var alphaError, VerifyCommitSignature: VerifyByCertifiedKeys), Is.True, alphaError);
            Assert.That(atBeta. TryAppend(byAB.Commit, out var betaError,  VerifyCommitSignature: VerifyByCertifiedKeys), Is.True, betaError);

            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var loadError), Is.True, loadError);

            foreach (var (name, history) in new[] { ("Alpha", atAlpha), ("Beta", atBeta), ("Alpha, loaded again", loaded!) })
            {

                Assert.That(history.TryGetCommit(commitId, out var held), Is.True, name);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(ChangeSetSignedAt(history, commitId),                     Is.EqualTo(all),     name);
                    Assert.That(held!.ChangeSet!.Signatures[0].KeyId,                    Is.EqualTo(alpha),   $"{name}: whoever gave it to be signed first");
                    Assert.That(SignedAt(history, commitId),                             Is.EqualTo(servers), name);
                    Assert.That(NamedBy(held, alpha),                                    Is.EqualTo(new[] { alpha, beta  }), name);
                    Assert.That(NamedBy(held, beta),                                     Is.EqualTo(new[] { alpha, gamma }), name);
                    Assert.That(held.Signatures.All(signature => VerifyByCertifiedKeys(held, history.Head.RoamingNetwork, signature)), Is.True, $"{name}: every signature checks against the ones it names");
                }

            }

        }

        /// <summary>
        /// The identifications of the keys the given commit is signed with at the given history, ordered.
        /// </summary>
        private static String[] SignedAt(RoamingNetworkHistory    History,
                                         RoamingNetworkCommit_Id  CommitId)

            => History.TryGetCommit(CommitId, out var commit)
                   ? [ .. commit.Signatures.Select(signature => signature.KeyId).Order(StringComparer.Ordinal) ]
                   : [];

        /// <summary>
        /// A commit signature counts only by the signatures of the change set it names: one naming a signature the commit
        /// does not hold can not be checked, one naming fewer than the quorum asks for does not suffice, and a commit
        /// holding a signature that covers the signatures of its change set unnamed (commitSignature/v1) takes no further
        /// signatures of its change set, as that one would not check any more (SPECIFICATION.md, section 5.4).
        /// </summary>
        [Test]
        public void A_commit_signature_counts_only_by_the_signatures_of_the_change_set_it_names()
        {

            var network    = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var history    = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");
            var other      = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");

            history.Signers = [ HolderSigner(network, "Alpha") ];
            other.  Signers = [ HolderSigner(network, "Beta")  ];

            var alpha      = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var gamma      = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Public.Id;
            var gammaKey   = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Private;

            var changeSet  = ChangeSetSignedBy(history.Head.RoamingNetwork, "Alpha", "Beta", "Gamma");
            var committed  = history.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[1] ]));

            Assert.That(committed.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), committed.ErrorResponse);

            var commit     = committed.Commit!;

            // Gamma's signature of the commit, naming the given signatures of its change set.
            RoamingNetworkCommitSignature ByGamma(params String[] Named)
            {
                var unsigned = new RoamingNetworkCommitSignature(RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, "Gamma", T0.AddMinutes(5), "ES256", gamma, "-", Named);
                return new RoamingNetworkCommitSignature(unsigned.Role, unsigned.Signer, unsigned.SignedAt, unsigned.Algorithm, unsigned.KeyId,
                                                         Convert.ToBase64String(COSEAlgorithm.ES256.Sign(commit.GetSigningBytes(unsigned), gammaKey, Deterministic: true)),
                                                         Named);
            }

            var notHeld      = new RoamingNetworkCommitSignature(RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, "Gamma", T0.AddMinutes(5), "ES256", gamma, "AAAA", [ alpha, gamma ]);
            var tooFew       = history.TryAddSignatures(commit.Id, [ ByGamma(alpha) ],            VerifyByCertifiedKeys, out _, out _, out var tooFewError);
            var notHeldHere  = history.TryAddSignatures(commit.Id, [ notHeld ],                   VerifyByCertifiedKeys, out _, out _, out var notHeldError);

            // Unnamed, Gamma's signature covers Alpha's and Beta's in their order: then the commit takes no further ones.
            var unnamed      = history.TryAddSignatures(commit.Id, [ commit.CreateSignature(gammaKey, gamma, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, "Gamma", T0.AddMinutes(5), NameChangeSetSignatures: false) ],
                                                        VerifyByCertifiedKeys, out _, out _, out var unnamedError);
            var byAG         = other.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[2] ]));
            var refused      = history.TryAppend(byAG.Commit!, out var refusedError, VerifyCommitSignature: VerifyByCertifiedKeys);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(tooFew,         Is.False);
                Assert.That(tooFewError,    Does.Contain("covers signatures of its change set that do not suffice"));
                Assert.That(notHeldHere,    Is.False);
                Assert.That(notHeldError,   Does.Contain($"covers a signature of its change set by '{gamma}', which the commit does not hold here"));
                Assert.That(unnamed,        Is.True, unnamedError);
                Assert.That(byAG.Status,    Is.EqualTo(RoamingNetworkCommitStatus.Committed), byAG.ErrorResponse);
                Assert.That(refused,        Is.False);
                Assert.That(refusedError,   Does.Contain("commitSignature/v1"));
            }

        }

        /// <summary>
        /// A history started from a snapshot holds no version its head was committed onto, so it can not check signatures
        /// of the change set of its head: it takes no further ones, also not with the commit taken again, and a signature of
        /// the commit only when it names every signature of the change set it holds (SPECIFICATION.md, section 5.4).
        /// </summary>
        [Test]
        public void A_history_started_from_a_snapshot_takes_no_further_signatures_of_the_change_set_of_its_head()
        {

            var network    = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var atAlpha    = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");
            var atBeta     = StartAttestedHistory(network, "Alpha", "Beta", "Gamma");

            atAlpha.Signers = [ HolderSigner(network, "Alpha") ];
            atBeta. Signers = [ HolderSigner(network, "Beta")  ];

            var alpha      = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var beta       = HolderKey(network.Id, "Beta",  POIKeyKind.Signing).Public.Id;
            var gamma      = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Public.Id;
            var gammaKey   = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Private;

            var changeSet  = ChangeSetSignedBy(atAlpha.Head.RoamingNetwork, "Alpha", "Beta", "Gamma");
            var byAB       = atAlpha.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[1] ]));
            var byAG       = atBeta. Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[2] ]));

            Assert.That(byAB.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), byAB.ErrorResponse);
            Assert.That(byAG.Status, Is.EqualTo(RoamingNetworkCommitStatus.Committed), byAG.ErrorResponse);
            Assert.That(RoamingNetworkHistory.TryFromSnapshot(atAlpha.ToSnapshotJSON(), out var follower, out var snapshotError), Is.True, snapshotError);

            var commit     = byAB.Commit!;

            // Gamma's signature of the commit, naming the given signatures of its change set.
            RoamingNetworkCommitSignature ByGamma(params String[] Named)
            {
                var unsigned = new RoamingNetworkCommitSignature(RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator, "Gamma", T0.AddMinutes(5), "ES256", gamma, "-", Named);
                return new RoamingNetworkCommitSignature(unsigned.Role, unsigned.Signer, unsigned.SignedAt, unsigned.Algorithm, unsigned.KeyId,
                                                         Convert.ToBase64String(COSEAlgorithm.ES256.Sign(commit.GetSigningBytes(unsigned), gammaKey, Deterministic: true)),
                                                         Named);
            }

            var notAll       = follower!.TryAddSignatures(commit.Id, [ ByGamma(alpha) ], VerifyByCertifiedKeys, out _, out _, out var notAllError);
            var all          = follower. TryAddSignatures(commit.Id, [ ByGamma(alpha, beta) ], VerifyByCertifiedKeys, out _, out _, out var allError);
            var furtherOne   = follower. TryAddChangeSetSignatures(commit.Id, [ changeSet.Signatures[2] ], null, out _, out _, out var furtherError);
            var takenAgain   = follower. TryAppend(byAG.Commit!, out var againError, VerifyCommitSignature: VerifyByCertifiedKeys);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(notAll,                                  Is.False);
                Assert.That(notAllError,                             Is.EqualTo($"The version the change set of the commit '{commit.Id}' applies to is not held here, so a signature of the commit must name every signature of its change set!"));
                Assert.That(all,                                     Is.True, allError);
                Assert.That(furtherOne,                              Is.False);
                Assert.That(furtherError,                            Is.EqualTo($"The version the change set of the commit '{commit.Id}' applies to is not held here, so it takes no further signatures of its change set!"));
                Assert.That(takenAgain,                              Is.False);
                Assert.That(againError,                              Is.EqualTo(furtherError));
                Assert.That(ChangeSetSignedAt(follower, commit.Id),  Is.EqualTo(new[] { alpha, beta }.Order(StringComparer.Ordinal).ToArray()));
            }

        }

        /// <summary>
        /// Hubs committing one change set of a quorum of two of three holders with other signatures, Alpha's and Beta's at
        /// one, Alpha's and Gamma's at the other, whether connected then or connecting afterwards: each ends up holding the
        /// commit with the signatures of its change set of all three holders and the signatures of both hubs.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public async Task Hubs_committing_one_change_set_with_other_signatures_end_up_with_all_of_them(Boolean ConnectedBefore)
        {

            var network  = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var anchor   = AnchorOf(network);

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));

            SignsAsHolder(hubA, network);
            SignsAsHolder(hubB, network);

            var alpha      = HolderKey(network.Id, "Alpha", POIKeyKind.Signing).Public.Id;
            var beta       = HolderKey(network.Id, "Beta",  POIKeyKind.Signing).Public.Id;
            var gamma      = HolderKey(network.Id, "Gamma", POIKeyKind.Signing).Public.Id;

            if (ConnectedBefore)
                await hubB.ConnectToAsync(hubA, anchor, VerifyCommitSignature: VerifyByCertifiedKeys);

            var changeSet  = ChangeSetSignedBy(hubA.History.Head.RoamingNetwork, "Alpha", "Beta", "Gamma");
            var atA        = hubA.History.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[1] ]));
            var atB        = hubB.History.Commit(changeSet.WithSignatures([ changeSet.Signatures[0], changeSet.Signatures[2] ]));

            Assert.That(atA.IsCommitted || atA.Status == RoamingNetworkCommitStatus.AlreadyCommitted, Is.True, atA.ErrorResponse);
            Assert.That(atB.IsCommitted || atB.Status == RoamingNetworkCommitStatus.AlreadyCommitted, Is.True, atB.ErrorResponse);

            var commitId   = atA.Commit!.Id;

            if (!ConnectedBefore)
                await hubB.ConnectToAsync(hubA, anchor, VerifyCommitSignature: VerifyByCertifiedKeys);

            var all        = new[] { alpha, beta, gamma }.Order(StringComparer.Ordinal).ToArray();
            var hubs       = new[] { alpha, beta }.Order(StringComparer.Ordinal).ToArray();
            var together   = await Eventually(() => ChangeSetSignedAt(hubA.History, commitId).SequenceEqual(all) &&
                                                    ChangeSetSignedAt(hubB.History, commitId).SequenceEqual(all) &&
                                                    SignedAt(hubA, commitId).SequenceEqual(hubs) &&
                                                    SignedAt(hubB, commitId).SequenceEqual(hubs));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(atB.Commit!.Id, Is.EqualTo(commitId), "not one commit");
                Assert.That(together,       Is.True, $"Alpha holds [{String.Join(", ", SignedAt(hubA, commitId))}] over [{String.Join(", ", ChangeSetSignedAt(hubA.History, commitId))}], " +
                                                     $"Beta [{String.Join(", ", SignedAt(hubB, commitId))}] over [{String.Join(", ", ChangeSetSignedAt(hubB.History, commitId))}]");
            }

        }

        #endregion

        #region Signed_withdrawals_replicate_live_and_across_offline_reconnects_without_reviving()

        [Test]
        public async Task Signed_withdrawals_replicate_live_and_across_offline_reconnects_without_reviving()
        {

            var network  = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var anchor   = AnchorOf(network);

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));
            await using var hubC = new HubNode("Gamma", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));

            await hubB.ConnectToAsync(hubA, anchor);
            var peerCB = await hubC.ConnectToAsync(hubB, anchor);

            var liveCS     = hubA.History.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(hubA.History.Head.RoamingNetwork, "dataSource", null, "live-withdraw") ],
                                 CreatedAt: T0.AddMinutes(1)
                             );
            var offlineCS  = hubA.History.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(hubA.History.Head.RoamingNetwork, "dataSource", null, "offline-withdraw") ],
                                 CreatedAt: T0.AddMinutes(2)
                             );

            Assert.That(hubA.History.CoSign(SignByHolders(liveCS,    network.Id, POIKeyKind.Signing, "Alpha")).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));
            Assert.That(hubA.History.CoSign(SignByHolders(offlineCS, network.Id, POIKeyKind.Signing, "Alpha")).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));

            Assert.That(await Eventually(() => hubB.History.PendingChangeSets.Count == 2 &&
                                               hubC.History.PendingChangeSets.Count == 2),
                        Is.True);

            // 1. Live withdrawal on Hub C propagates to Hub B and Hub A.
            var (gammaPriv, gammaPub) = HolderKey(network.Id, "Gamma", POIKeyKind.Signing);
            var liveWithdrawal        = RoamingNetworkChangeSetWithdrawal.Create(liveCS, gammaPriv, gammaPub.Id, COSEAlgorithm.ES256, T0.AddMinutes(3));

            Assert.That(hubC.History.Withdraw(liveWithdrawal).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Withdrawn));

            Assert.That(await Eventually(() => !hubB.History.TryGetPendingChangeSet(liveCS.Id, out _) &&
                                               !hubA.History.TryGetPendingChangeSet(liveCS.Id, out _)),
                        Is.True,
                        "Live withdrawal on Hub C did not propagate to Hub B and Hub A.");

            // Re-submitting the withdrawn change set on Hub A is refused.
            Assert.That(hubA.History.CoSign(SignByHolders(liveCS, network.Id, POIKeyKind.Signing, "Alpha", "Beta")).Status,
                        Is.EqualTo(RoamingNetworkCoSigningStatus.Refused));

            // 2. Offline withdrawal: disconnect Hub C, withdraw offlineCS on Hub A (propagates to Hub B), then reconnect Hub C.
            await peerCB.DisposeAsync();
            hubC.Peers.Remove(peerCB);

            var (betaPriv, betaPub) = HolderKey(network.Id, "Beta", POIKeyKind.Signing);
            var offlineWithdrawal   = RoamingNetworkChangeSetWithdrawal.Create(offlineCS, betaPriv, betaPub.Id, COSEAlgorithm.ES256, T0.AddMinutes(4));

            Assert.That(hubA.History.Withdraw(offlineWithdrawal).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Withdrawn));
            Assert.That(await Eventually(() => hubB.History.PendingChangeSets.Count == 0),  Is.True);
            Assert.That(hubC.History.PendingChangeSets.Select(cs => cs.Id),  Is.EqualTo(new[] { offlineCS.Id }), "Hub C still holds offlineCS while disconnected.");

            // Reconnect Hub C to Hub B: Hub C must learn the withdrawal and NOT revive offlineCS on Hub B or Hub A!
            await hubC.ConnectToAsync(hubB, anchor);

            Assert.That(await Eventually(() => hubC.History.PendingChangeSets.Count == 0),
                        Is.True,
                        "Hub C did not apply the active withdrawal on reconnect.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(hubA.History.PendingChangeSets,  Is.Empty);
                Assert.That(hubB.History.PendingChangeSets,  Is.Empty);
                Assert.That(hubC.History.PendingChangeSets,  Is.Empty);
                Assert.That(hubC.History.CoSign(SignByHolders(offlineCS, network.Id, POIKeyKind.Signing, "Gamma")).Status,
                            Is.EqualTo(RoamingNetworkCoSigningStatus.Refused));
            }

        }

        #endregion

        #region Shareholder_admission_and_dismissal_key_statements_replicate_across_hubs_and_reject_outsiders()

        [Test]
        public async Task Shareholder_admission_and_dismissal_key_statements_replicate_across_hubs_and_reject_outsiders()
        {

            // Start with 2-of-2 RNO (Alpha and Beta); Gamma runs Hub C and asks to join (making it 2-of-3).
            var initialNetwork  = BuildQuorumNetwork(2, T0, "Alpha", "Beta");
            var anchor          = AnchorOf(initialNetwork);
            var operatorId      = initialNetwork.Operator!.Id;

            await using var hubA = new HubNode("Alpha", StartAttestedHistory(initialNetwork, "Alpha", "Beta"));
            await using var hubB = new HubNode("Beta",  StartAttestedHistory(initialNetwork, "Alpha", "Beta"));
            await using var hubC = new HubNode("Gamma", StartAttestedHistory(initialNetwork, "Alpha", "Beta"));

            await hubB.ConnectToAsync(hubA, anchor);
            await hubC.ConnectToAsync(hubB, anchor);

            var threeHolders      = new[] { "Alpha", "Beta", "Gamma" };
            var threeIdentityKeys = threeHolders.Select (h => HolderKey(initialNetwork.Id, h, POIKeyKind.Identity).Public).
                                                 OrderBy(k => k.Id, StringComparer.Ordinal).
                                                 ToArray();

            // Outsider guard: Gamma (not yet a current RNO holder) cannot put a key statement into pendingKeyStatements on its own!
            var outsiderProposal  = RoamingNetworkKeyStatement.Create(
                                        HolderKey(initialNetwork.Id, "Gamma", POIKeyKind.Identity).Private,
                                        COSEAlgorithm.ES512,
                                        2,
                                        initialNetwork.Id,
                                        operatorId,
                                        threeIdentityKeys,
                                        T0.AddMinutes(1),
                                        T0.AddDays(30)
                                    );

            var outsiderResult    = hubC.History.ProposeKeyStatement(outsiderProposal);

            Assert.That(outsiderResult.Status,           Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Refused));
            Assert.That(hubC.History.PendingKeyStatements, Is.Empty);

            // 1. Admit Gamma (2-of-2 -> 2-of-3): Alpha signs candidate key statement on Hub A -> Pending.
            var admitByAlpha      = RoamingNetworkKeyStatement.Create(
                                        HolderKey(initialNetwork.Id, "Alpha", POIKeyKind.Identity).Private,
                                        COSEAlgorithm.ES512,
                                        2,
                                        initialNetwork.Id,
                                        operatorId,
                                        threeIdentityKeys,
                                        T0.AddMinutes(1),
                                        T0.AddDays(30)
                                    );

            var admitAlphaResult  = hubA.History.ProposeKeyStatement(admitByAlpha);

            Assert.That(admitAlphaResult.Status, Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Pending), admitAlphaResult.ErrorResponse);

            Assert.That(await Eventually(() => hubB.History.PendingKeyStatements.Count == 1 &&
                                               hubC.History.PendingKeyStatements.Count == 1),
                        Is.True,
                        "Pending key statement admitting Gamma did not replicate to Hub B and Hub C.");

            // Beta signs the candidate key statement on Hub B -> Ready (2 of 2 current holders & 2 of 3 proposed holders!).
            var admitByBeta       = hubB.History.PendingKeyStatements[0].WithSignature(
                                        HolderKey(initialNetwork.Id, "Beta", POIKeyKind.Identity).Private,
                                        COSEAlgorithm.ES512
                                    );

            var admitBetaResult   = hubB.History.ProposeKeyStatement(admitByBeta);

            Assert.That(admitBetaResult.Status, Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Ready), admitBetaResult.ErrorResponse);

            Assert.That(await Eventually(() => hubA.History.TryGetPendingKeyStatement(admitByAlpha.ContentDigest, out var onA) && onA.Status == RoamingNetworkKeyStatementProposalStatus.Ready &&
                                               hubC.History.TryGetPendingKeyStatement(admitByAlpha.ContentDigest, out var onC) && onC.Status == RoamingNetworkKeyStatementProposalStatus.Ready),
                        Is.True,
                        "Completed ('Ready') key statement did not replicate to all three hubs.");

            // Every hub has the exact same keyStatement JSON (canonical signature ordering by keyId).
            var readyStatement = hubB.History.PendingKeyStatements[0];
            Assert.That(JToken.DeepEquals(hubA.History.PendingKeyStatements[0].ToJSON(), readyStatement.ToJSON()), Is.True);
            Assert.That(JToken.DeepEquals(hubC.History.PendingKeyStatements[0].ToJSON(), readyStatement.ToJSON()), Is.True);

            // Hub B creates the Admit change set embedding readyStatement, signed by Beta's identity & signing keys;
            // Gamma adds its proof-of-possession on Hub C; Alpha adds its quorum signatures on Hub A -> Committed!
            var currentOp          = hubB.History.Head.RoamingNetwork.Operator!;
            var threeCertificates  = threeHolders.Select (h => RoamingNetworkSigningKeyCertificate.Create(
                                                                   HolderKey(initialNetwork.Id, h, POIKeyKind.Identity).Private,
                                                                   COSEAlgorithm.ES512,
                                                                   operatorId,
                                                                   HolderKey(initialNetwork.Id, h, POIKeyKind.Signing).Public,
                                                                   T0.AddMinutes(1))).
                                                  OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).
                                                  ToArray();

            var admitChangeSet     = hubB.History.Head.RoamingNetwork.CreateChangeSet([
                                         RoamingNetworkChange.UpdateProperty(currentOp,
                                                                             POIPartyKeys.IdentityKeysProperty,
                                                                             new JArray(currentOp.IdentityKeys.Select(k => k.ToJSON(Embedded: true))),
                                                                             new JArray(threeIdentityKeys.     Select(k => k.ToJSON(Embedded: true)))),
                                         RoamingNetworkChange.UpdateProperty(currentOp,
                                                                             RoamingNetworkKeyStatement.JSONProperty,
                                                                             currentOp.KeyStatement!.ToJSON(Embedded: true),
                                                                             readyStatement.         ToJSON(Embedded: true)),
                                         RoamingNetworkChange.UpdateProperty(currentOp,
                                                                             RoamingNetworkSigningKeyCertificate.JSONProperty,
                                                                             new JArray(currentOp.SigningKeyCertificates.Select(c => c.ToJSON(Embedded: true))),
                                                                             new JArray(threeCertificates.               Select(c => c.ToJSON(Embedded: true))))
                                     ], CreatedAt: T0.AddMinutes(2));

            var betaSignedAdmit    = SignByHolders(SignByHolders(admitChangeSet, initialNetwork.Id, POIKeyKind.Identity, "Beta"),
                                                   initialNetwork.Id, POIKeyKind.Signing, "Beta");

            Assert.That(hubB.History.CoSign(betaSignedAdmit).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));
            Assert.That(await Eventually(() => hubC.History.PendingChangeSets.Count == 1 &&
                                               hubA.History.PendingChangeSets.Count == 1),
                        Is.True);

            // Gamma adds proof-of-possession on Hub C.
            var gammaPoP = SignByHolders(admitChangeSet, initialNetwork.Id, POIKeyKind.Identity, "Gamma").Signatures;
            Assert.That(hubC.History.AddPendingSignatures(admitChangeSet.Id, gammaPoP).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));
            Assert.That(await Eventually(() => hubA.History.PendingChangeSets[0].Signatures.Length == 3),  Is.True);

            // Alpha adds its identity & signing signatures on Hub A -> commits and clears PendingKeyStatements on all hubs!
            var alphaSigs = SignByHolders(SignByHolders(admitChangeSet, initialNetwork.Id, POIKeyKind.Identity, "Alpha"),
                                          initialNetwork.Id, POIKeyKind.Signing, "Alpha").Signatures;

            Assert.That(hubA.History.AddPendingSignatures(admitChangeSet.Id, alphaSigs).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Committed));

            Assert.That(await Eventually(() => hubB.History.Head.Commit.Id == hubA.History.Head.Commit.Id &&
                                               hubC.History.Head.Commit.Id == hubA.History.Head.Commit.Id &&
                                               hubA.History.PendingKeyStatements.Count == 0               &&
                                               hubB.History.PendingKeyStatements.Count == 0               &&
                                               hubC.History.PendingKeyStatements.Count == 0),
                        Is.True,
                        "Admitting Gamma did not commit and clear pending key statements across all three hubs.");

            // 2. Dismiss Gamma (2-of-3 -> 2-of-2), completing on Hub B after Hub A goes offline!
            var twoHolders        = new[] { "Alpha", "Beta" };
            var twoIdentityKeys   = twoHolders.Select (h => HolderKey(initialNetwork.Id, h, POIKeyKind.Identity).Public).
                                               OrderBy(k => k.Id, StringComparer.Ordinal).
                                               ToArray();

            var dismissByAlpha    = RoamingNetworkKeyStatement.Create(
                                        HolderKey(initialNetwork.Id, "Alpha", POIKeyKind.Identity).Private,
                                        COSEAlgorithm.ES512,
                                        2,
                                        initialNetwork.Id,
                                        operatorId,
                                        twoIdentityKeys,
                                        T0.AddMinutes(3),
                                        T0.AddDays(30)
                                    );

            Assert.That(hubA.History.ProposeKeyStatement(dismissByAlpha).Status,  Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Pending));
            Assert.That(await Eventually(() => hubB.History.PendingKeyStatements.Count == 1),  Is.True);

            var dismissReady      = hubB.History.ProposeKeyStatement(
                                        hubB.History.PendingKeyStatements[0].WithSignature(
                                            HolderKey(initialNetwork.Id, "Beta", POIKeyKind.Identity).Private,
                                            COSEAlgorithm.ES512
                                        )
                                    );

            Assert.That(dismissReady.Status, Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Ready));
            Assert.That(await Eventually(() => hubA.History.TryGetPendingKeyStatement(dismissByAlpha.ContentDigest, out var r) &&
                                               r.Status == RoamingNetworkKeyStatementProposalStatus.Ready),
                        Is.True);

            var opThree           = hubA.History.Head.RoamingNetwork.Operator!;
            var twoCertificates   = twoHolders.Select (h => RoamingNetworkSigningKeyCertificate.Create(
                                                                HolderKey(initialNetwork.Id, h, POIKeyKind.Identity).Private,
                                                                COSEAlgorithm.ES512,
                                                                operatorId,
                                                                HolderKey(initialNetwork.Id, h, POIKeyKind.Signing).Public,
                                                                T0.AddMinutes(3))).
                                               OrderBy(c => c.SigningKey.Id, StringComparer.Ordinal).
                                               ToArray();

            var dismissChangeSet  = hubA.History.Head.RoamingNetwork.CreateChangeSet([
                                        RoamingNetworkChange.UpdateProperty(opThree,
                                                                            POIPartyKeys.IdentityKeysProperty,
                                                                            new JArray(opThree.IdentityKeys.Select(k => k.ToJSON(Embedded: true))),
                                                                            new JArray(twoIdentityKeys.     Select(k => k.ToJSON(Embedded: true)))),
                                        RoamingNetworkChange.UpdateProperty(opThree,
                                                                            RoamingNetworkKeyStatement.JSONProperty,
                                                                            opThree.KeyStatement!.ToJSON(Embedded: true),
                                                                            dismissReady.KeyStatement!.ToJSON(Embedded: true)),
                                        RoamingNetworkChange.UpdateProperty(opThree,
                                                                            RoamingNetworkSigningKeyCertificate.JSONProperty,
                                                                            new JArray(opThree.SigningKeyCertificates.Select(c => c.ToJSON(Embedded: true))),
                                                                            new JArray(twoCertificates.               Select(c => c.ToJSON(Embedded: true))))
                                    ], CreatedAt: T0.AddMinutes(4));

            // Alpha submits its half of the dismissal change set on Hub A, which replicates to Hub B; then Hub A goes offline!
            Assert.That(hubA.History.CoSign(SignByHolders(SignByHolders(dismissChangeSet, initialNetwork.Id, POIKeyKind.Identity, "Alpha"),
                                                          initialNetwork.Id, POIKeyKind.Signing, "Alpha")).Status,
                        Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));

            Assert.That(await Eventually(() => hubB.History.PendingChangeSets.Count == 1),  Is.True);

            await hubA.StopServerAsync();

            // Beta finishes the dismissal on Hub B while Hub A is down -> commits on Hub B and replicates to Hub C!
            var betaDismissSigs = SignByHolders(SignByHolders(dismissChangeSet, initialNetwork.Id, POIKeyKind.Identity, "Beta"),
                                                initialNetwork.Id, POIKeyKind.Signing, "Beta").Signatures;

            var dismissCommitted = hubB.History.AddPendingSignatures(dismissChangeSet.Id, betaDismissSigs);

            Assert.That(dismissCommitted.Status, Is.EqualTo(RoamingNetworkCoSigningStatus.Committed), dismissCommitted.ErrorResponse);

            Assert.That(await Eventually(() => hubC.History.Head.Commit.Id == hubB.History.Head.Commit.Id &&
                                               hubB.History.PendingKeyStatements.Count == 0               &&
                                               hubC.History.PendingKeyStatements.Count == 0),
                        Is.True);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(POIPartyKeys.Holders(hubB.History.Head.RoamingNetwork.Operator!.IdentityKeys),  Is.EquivalentTo(twoHolders));
                Assert.That(POIPartyKeys.Holders(hubC.History.Head.RoamingNetwork.Operator!.IdentityKeys),  Is.EquivalentTo(twoHolders));
                Assert.That(RoamingNetworkKeyStatement.TryVerifyChain(hubB.History.KeyStatements(),
                                                                      anchor.Holders,
                                                                      out var latestVerified,
                                                                      out var holderMap,
                                                                      out var chainError,
                                                                      anchor.MinConsensus,
                                                                      Timestamp.Now),
                            Is.True,
                            chainError);
                Assert.That(holderMap!.Values,  Is.EquivalentTo(twoHolders));
                Assert.That(latestVerified!.ContentDigest,  Is.EqualTo(dismissByAlpha.ContentDigest));
            }

        }

        #endregion

        #region Pending_key_statements_and_signed_withdrawals_survive_store_reload_and_compaction()

        [Test]
        public void Pending_key_statements_and_signed_withdrawals_survive_store_reload_and_compaction()
        {

            var network    = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            var store      = new RoamingNetworkHistoryMemoryStore();
            var retention  = new RoamingNetworkHistoryRetention { RetainCommits = 1, CompactAfterLogEntries = 1000 };
            var history    = RoamingNetworkHistory.Start(network, Store: store, Retention: retention);

            // Advance two commits so compaction drops genesis.
            for (var step = 1; step <= 2; step++)
            {
                var cs = history.Head.RoamingNetwork.CreateChangeSet(
                             [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, $"v{step}") ],
                             CreatedAt: T0.AddMinutes(step)
                         );
                Assert.That(history.Commit(SignByHolders(cs, network.Id, POIKeyKind.Signing, "Alpha", "Beta")).IsCommitted, Is.True);
            }

            // 1. Submit and withdraw a pending change set on the current head.
            var toWithdraw = history.Head.RoamingNetwork.CreateChangeSet(
                                 [ RoamingNetworkChange.UpdateProperty(history.Head.RoamingNetwork, "dataSource", null, "withdrawn") ],
                                 CreatedAt: T0.AddMinutes(3)
                             );
            Assert.That(history.CoSign(SignByHolders(toWithdraw, network.Id, POIKeyKind.Signing, "Alpha")).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Pending));

            var (gammaPriv, gammaPub) = HolderKey(network.Id, "Gamma", POIKeyKind.Signing);
            var withdrawal            = RoamingNetworkChangeSetWithdrawal.Create(toWithdraw, gammaPriv, gammaPub.Id, COSEAlgorithm.ES256, T0.AddMinutes(3));
            Assert.That(history.Withdraw(withdrawal).Status,  Is.EqualTo(RoamingNetworkCoSigningStatus.Withdrawn));

            // 2. Propose a pending key statement on the current head.
            var candidateStatement = RoamingNetworkKeyStatement.Create(
                                         HolderKey(network.Id, "Alpha", POIKeyKind.Identity).Private,
                                         COSEAlgorithm.ES512,
                                         2,
                                         network.Id,
                                         network.Operator!.Id,
                                         network.Operator.IdentityKeys,
                                         T0.AddMinutes(4),
                                         T0.AddDays(30)
                                     );
            Assert.That(history.ProposeKeyStatement(candidateStatement).Status,  Is.EqualTo(RoamingNetworkKeyStatementProposalStatus.Pending));

            // Compact and reload from store.
            Assert.That(history.Compact(out var compactError),                 Is.True, compactError);
            Assert.That(RoamingNetworkHistory.TryLoad(store, out var loaded, out var loadError),  Is.True, loadError);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(loaded!.ActiveWithdrawals,                                 Has.Count.EqualTo(1));
                Assert.That(loaded.ActiveWithdrawals[0],                               Is.EqualTo(withdrawal));
                Assert.That(loaded.CoSign(SignByHolders(toWithdraw, network.Id, POIKeyKind.Signing, "Alpha", "Beta")).Status,
                            Is.EqualTo(RoamingNetworkCoSigningStatus.Refused));
                Assert.That(loaded.PendingKeyStatements,                               Has.Count.EqualTo(1));
                Assert.That(loaded.PendingKeyStatements[0].ContentDigest,              Is.EqualTo(candidateStatement.ContentDigest));
            }

        }

        #endregion

        #region HTTP_and_WebSocket_pending_key_statement_endpoints_work_and_enforce_authorization()

        [Test]
        public async Task HTTP_and_WebSocket_pending_key_statement_endpoints_work_and_enforce_authorization()
        {

            var network  = BuildQuorumNetwork(2, T0, "Alpha", "Beta", "Gamma");
            await using var hub = new HubNode("Alpha", StartAttestedHistory(network, "Alpha", "Beta", "Gamma"));

            using var httpClient = new HttpClient { BaseAddress = hub.HistoryHTTPURI };

            var byAlpha  = RoamingNetworkKeyStatement.Create(
                               HolderKey(network.Id, "Alpha", POIKeyKind.Identity).Private,
                               COSEAlgorithm.ES512,
                               2,
                               network.Id,
                               network.Operator!.Id,
                               network.Operator.IdentityKeys,
                               T0.AddMinutes(1),
                               T0.AddDays(30)
                           );

            // Without authorization, HTTP POST is 403 Forbidden.
            hub.API.AuthorizeChangeSetSubmission  = null;
            hub.API.AuthorizeKeyStatementProposal = null;

            using (var forbiddenResp = await httpClient.PostAsync("keyStatements/pending", new StringContent(byAlpha.ToJSON().ToString(), Encoding.UTF8, "application/json")))
            {
                Assert.That(forbiddenResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            // Enable authorization and subscribe over WebSocket.
            hub.API.AuthorizeKeyStatementProposal = (_, _) => true;

            await using var wsClient = await HistoryWebSocketTests.TestClient.Connect(hub.WebSocketURI);
            await wsClient.Request("1", "subscribe", new JObject(new JProperty("topics", new JArray(POI_API.PendingKeyStatementsTopic))));

            // Submit first signature over HTTP -> 202 Accepted + WebSocket push.
            using var pendingResp = await httpClient.PostAsync("keyStatements/pending", new StringContent(byAlpha.ToJSON().ToString(), Encoding.UTF8, "application/json"));
            var pendingBody       = JObject.Parse(await pendingResp.Content.ReadAsStringAsync());
            var (pushedPending, _) = await wsClient.NextPush();

            // Fetch via HTTP GET list & single item.
            var listBody          = JObject.Parse(await httpClient.GetStringAsync("keyStatements/pending"));
            var itemBody          = JObject.Parse(await httpClient.GetStringAsync($"keyStatements/pending/{byAlpha.ContentDigest}"));

            // Add second signature over WebSocket -> status "ready" + WebSocket push.
            var byBeta            = byAlpha.WithSignature(HolderKey(network.Id, "Beta", POIKeyKind.Identity).Private, COSEAlgorithm.ES512);
            var wsReady           = await wsClient.Request("2", "proposeKeyStatement", new JObject(new JProperty("keyStatement", byBeta.ToJSON(Embedded: true))));
            var (pushedReady, _)  = await wsClient.NextPush();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(pendingResp.StatusCode,                               Is.EqualTo(HttpStatusCode.Accepted));
                Assert.That(pendingBody["status"]?.Value<String>(),               Is.EqualTo("pending"));
                Assert.That(pushedPending.Action,                                 Is.EqualTo("pendingKeyStatement"));
                Assert.That(pushedPending.Payload!["status"]?.Value<String>(),    Is.EqualTo("pending"));
                Assert.That(listBody["pendingKeyStatements"]?.Count(),            Is.EqualTo(1));
                Assert.That(itemBody["statementId"]?.Value<String>(),             Is.EqualTo(byAlpha.ContentDigest));
                Assert.That(wsReady.Payload!["status"]?.Value<String>(),          Is.EqualTo("ready"));
                Assert.That(pushedReady.Payload!["status"]?.Value<String>(),      Is.EqualTo("ready"));
            }

        }

        #endregion

    }

}

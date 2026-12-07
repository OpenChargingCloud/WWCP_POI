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

using System.Net.WebSockets;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// How a peer keeps its history in sync with another server.
    /// </summary>
    public sealed class RoamingNetworkPeerOptions
    {

        /// <summary>
        /// Whether to subscribe to complete commits ("commits") rather than to commit announcements
        /// ("commitAnnouncements") followed by fetching the commits. Default: complete commits.
        /// </summary>
        public Boolean                             PushCompleteCommits         { get; init; } = true;

        /// <summary>
        /// Whether to follow the admin status and status too. Default: yes.
        /// </summary>
        public Boolean                             FollowStatus                { get; init; } = true;

        /// <summary>
        /// Whether to push the commits of this history the other server misses: after connecting, and every new one.
        /// The other server must allow it (AuthorizeCommitPush). Default: yes.
        /// </summary>
        public Boolean                             PushCommits                 { get; init; } = true;

        /// <summary>
        /// Whether to push the status set at this history to the other server, set here or taken from elsewhere, but not from
        /// the other server: after connecting the status it has differently, then every change. The other server must allow it
        /// (AuthorizeStatusPush). Default: yes.
        /// </summary>
        public Boolean                             PushStatus                  { get; init; } = true;

        /// <summary>
        /// The number of status updates pushed at once, at most the batch size of the other server.
        /// </summary>
        public Int32                               MaxStatusUpdatesPerRequest  { get; init; } = POIWebSocketServer.DefaultMaxBatchSize;

        /// <summary>
        /// The store to keep a history started from a snapshot in, e.g. at first or when the other server knew none of its commits:
        /// its content is replaced then. A history given to the peer keeps the store it has.
        /// </summary>
        public IRoamingNetworkHistoryStore?       Store                       { get; init; }

        /// <summary>
        /// What a history started from a snapshot keeps; everything, unless given.
        /// </summary>
        public RoamingNetworkHistoryRetention?    Retention                   { get; init; }

        /// <summary>
        /// Where the history keeps the commits it drops when compacting, e.g. a RoamingNetworkHistoryFileArchive.
        /// </summary>
        public IRoamingNetworkHistoryArchive?     Archive                     { get; init; }

        /// <summary>
        /// The trust anchor of the roaming network (SPECIFICATION.md, section 8.6), e.g. as scanned from the QR code of its
        /// operator: a history the peer starts from the other server, at first, anew or in the next epoch, is taken only
        /// when it is anchored in it (section 10.5). The head of a snapshot must be attested in the role of the roaming
        /// network operator by signing keys of as many holders as the trust anchor and the key statement require, each
        /// certified by an identity key it names; the checkpoint a history joins from must be signed so. Without it, the
        /// peer starts no history from the other server: it only continues the one given to it.
        /// </summary>
        public RoamingNetworkTrustAnchor?          TrustAnchor                 { get; init; }

        /// <summary>
        /// Given the key statements of the operator of the roaming network as the other server gives them, the oldest
        /// first, the trust anchor they lead to from the one trusted so far, or null where they lead nowhere
        /// (SPECIFICATION.md, section 8.6, succession over several statements; RoamingNetworkFollowerTrust.FollowChain).
        /// Asked before the peer starts a history from the other server: the holders of the keys of an operator change
        /// over time, and a trust anchor from before such a change is led to the keys of today by the key statements in
        /// between, each signed by the quorum before it. The trust anchor given is the one a history is anchored in
        /// from then on. Without it, only the TrustAnchor counts: one older than the keys of the head is refused.
        /// </summary>
        public Func<IReadOnlyList<RoamingNetworkKeyStatement>, RoamingNetworkTrustAnchor?>?  FollowKeyStatements  { get; init; }

        /// <summary>
        /// The number of commits asked for at once while catching up.
        /// </summary>
        public Int32                               MaxCommitsPerRequest        { get; init; } = RoamingNetworkHistory.DefaultMaxCommits;

        /// <summary>
        /// How many of the latest commits held at both servers have their signatures exchanged once connected: a change set
        /// committed at both at the same time, or a commit signed at one while they were apart, carries some of them on each
        /// side. Those of the other server are taken, those it lacks pushed, if PushCommits. 0 exchanges none.
        /// </summary>
        public Int32                               ExchangeSignaturesOfLatestCommits  { get; init; } = DefaultExchangeSignaturesOfLatestCommits;

        /// <summary>
        /// The default number of the latest commits whose signatures are exchanged once connected.
        /// </summary>
        public const Int32                         DefaultExchangeSignaturesOfLatestCommits  = 16;

        /// <summary>
        /// How long to wait for the answer to a request, before the connection counts as broken.
        /// </summary>
        public TimeSpan                            RequestTimeout              { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// The first delay before connecting again; it doubles with every failure, up to MaxReconnectDelay.
        /// </summary>
        public TimeSpan                            MinReconnectDelay           { get; init; } = TimeSpan.FromSeconds(1);

        /// <summary>
        /// The longest delay before connecting again.
        /// </summary>
        public TimeSpan                            MaxReconnectDelay           { get; init; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// The largest message accepted from the other server, e.g. a snapshot: 64 MiB.
        /// </summary>
        public Int64                               MaxMessageBytes             { get; init; } = 64 * 1024 * 1024;

        /// <summary>
        /// Configure the WebSocket before it connects, e.g. with credentials or a client certificate. Its certificate
        /// validation is <see cref="ServerCertificateRevocation.Validate"/> unless set here: trusted by this machine,
        /// and not revoked.
        /// </summary>
        public Action<ClientWebSocketOptions>?     ConfigureWebSocket          { get; init; }

        /// <summary>
        /// Verifies the signatures of change sets in addition to their owners' keys, if given.
        /// </summary>
        public VerifyChangeSetSignatureDelegate?   VerifyChangeSetSignature    { get; init; }

        /// <summary>
        /// Verifies the signatures of signed commits with trusted keys; without it, signed commits are not taken.
        /// </summary>
        public VerifyCommitSignatureDelegate?      VerifyCommitSignature       { get; init; }

        /// <summary>
        /// The roles every commit must be signed in; none by default.
        /// </summary>
        public IReadOnlyCollection<String>?        RequiredSignatureRoles      { get; init; }

        /// <summary>
        /// Whether to take the checkpoints of the other server, checked against this history. Default: yes.
        /// </summary>
        public Boolean                             FollowCheckpoints           { get; init; } = true;

        /// <summary>
        /// Whether to push the checkpoints made or taken here, and new signatures of checkpoints, e.g. of a witness. Default: yes.
        /// </summary>
        public Boolean                             PushCheckpoints             { get; init; } = true;

        /// <summary>
        /// Whether a history the peer starts begins with the version of the latest checkpoint of the other server carrying
        /// the signatures required, and takes the commits since from there (SPECIFICATION.md, section 10.5), rather than with
        /// the head: a witnessed version to start from, and its line of checkpoints with it. Only while following
        /// checkpoints with a VerifyCheckpointSignature, and only from a checkpoint signed as the TrustAnchor requires;
        /// without such a checkpoint, it starts from the head. Only a history joined so is proven to follow the one held
        /// here when the other server knows none of its commits. Default: yes.
        /// </summary>
        public Boolean                             JoinFromCheckpoint          { get; init; } = true;

        /// <summary>
        /// Whether to follow the other server into its next epoch (SPECIFICATION.md, section 11): a history whose final
        /// checkpoint closed its epoch starts the next one itself, one without it from the other server, anchored in the
        /// TrustAnchor, never in an epoch before; the history of the epoch before stays as it is (OnHistoryReplaced).
        /// Default: yes.
        /// </summary>
        public Boolean                             FollowEpochs                { get; init; } = true;

        /// <summary>
        /// The store to keep the history of a next epoch in, by the number of the epoch, e.g. a directory of its own: the
        /// store of the epoch before keeps that one. None, unless given.
        /// </summary>
        public Func<UInt32, IRoamingNetworkHistoryStore?>?  EpochStore     { get; init; }

        /// <summary>
        /// Verifies the signatures of checkpoints with trusted keys; without it, signed checkpoints are not taken. A signature
        /// it does not verify is left out of a checkpoint taken, and refuses nothing.
        /// </summary>
        public VerifyCheckpointSignatureDelegate?  VerifyCheckpointSignature   { get; init; }

        /// <summary>
        /// The roles every checkpoint must be signed in: the roaming network operator by default.
        /// </summary>
        public IReadOnlyCollection<String>?        RequiredCheckpointSignatureRoles  { get; init; } = [ RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator ];

        /// <summary>
        /// Verifies the signatures of attestations with keys trusted independently of the network, e.g. the signing keys of
        /// the roaming network operator: with it, the peer takes the attestations of the other server, so that this server
        /// serves proofs of charging stations with them; without it, it takes none.
        /// </summary>
        public VerifyAttestationDelegate?          VerifyAttestation           { get; init; }

        /// <summary>
        /// Whether to push the root attestations made or taken here to the other server (<c>addAttestations</c>), without
        /// echoing attestations back to the server they came from (SPECIFICATION.md, section 8.5). Default: yes.
        /// </summary>
        public Boolean                             PushAttestations            { get; init; } = true;

        /// <summary>
        /// Whether to take the price statements of the other server, checked against this history, and those of its
        /// checkpoints, so that this server serves them as well. Default: yes.
        /// </summary>
        public Boolean                             FollowPriceStatements       { get; init; } = true;

        /// <summary>
        /// Whether to push the price statements taken here, made here or taken from elsewhere, but not from the other server:
        /// after connecting those it misses, then every new one, e.g. from a server of a charging station operator to the
        /// one of the roaming network operator. Default: yes.
        /// </summary>
        public Boolean                             PushPriceStatements         { get; init; } = true;

        /// <summary>
        /// Whether to take the operational status statements of the other server, checked against this history, and those of
        /// its checkpoints (SPECIFICATION.md, section 12.6). Default: yes.
        /// </summary>
        public Boolean                             FollowStatusStatements      { get; init; } = true;

        /// <summary>
        /// Whether to push the operational status statements taken here, made here or taken from elsewhere, but not from the
        /// other server. Default: yes.
        /// </summary>
        public Boolean                             PushStatusStatements        { get; init; } = true;

        /// <summary>
        /// Whether to take the change sets waiting for signatures and their withdrawals from the other server, checked
        /// against this history (SPECIFICATION.md, section 4.2). Default: yes.
        /// </summary>
        public Boolean                             FollowPendingChangeSets     { get; init; } = true;

        /// <summary>
        /// Whether to push the change sets waiting for signatures here, newly added co-signatures, and signed withdrawals
        /// to the other server (SPECIFICATION.md, section 4.2). The other server must allow submitting change sets
        /// (<see cref="POI_API.AuthorizeChangeSetSubmission"/>). Default: yes.
        /// </summary>
        public Boolean                             PushPendingChangeSets       { get; init; } = true;

        /// <summary>
        /// Whether to take the candidate key statements of the roaming network operator waiting for quorum signatures or
        /// ready from the other server, checked against the head of this history (SPECIFICATION.md, section 4.2).
        /// Default: yes.
        /// </summary>
        public Boolean                             FollowPendingKeyStatements  { get; init; } = true;

        /// <summary>
        /// Whether to push the candidate key statements of the roaming network operator proposed or co-signed here to the
        /// other server (SPECIFICATION.md, section 4.2). Default: yes.
        /// </summary>
        public Boolean                             PushPendingKeyStatements    { get; init; } = true;

        /// <summary>
        /// The limits for reading change sets, the default ones otherwise.
        /// </summary>
        public RoamingNetworkChangeSetLimits?      ChangeSetLimits             { get; init; }

        /// <summary>
        /// Further topics of the other server to subscribe to, e.g. <see cref="POI_API.PendingChangeSetsTopic"/>: what
        /// it pushes of them is not taken by the peer, but told, <see cref="RoamingNetworkPeer.OnNotice"/>. A topic the
        /// other server does not know is left out.
        /// </summary>
        public IReadOnlyCollection<String>?        FurtherTopics               { get; init; }

    }

}

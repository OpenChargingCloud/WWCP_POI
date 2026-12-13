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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Called for every checkpoint a history takes, made here or taken from another server,
    /// while the history is locked: return quickly and do not change the history from here.
    /// </summary>
    /// <param name="Checkpoint">The checkpoint.</param>
    public delegate void OnRoamingNetworkCheckpointDelegate(RoamingNetworkCheckpoint Checkpoint);

    /// <summary>
    /// Called for every checkpoint a history takes new signatures of, e.g. of a witness,
    /// while the history is locked: return quickly and do not change the history from here.
    /// </summary>
    /// <param name="Checkpoint">The checkpoint with all its signatures.</param>
    /// <param name="NewSignatures">The signatures taken now.</param>
    public delegate void OnRoamingNetworkCheckpointSignaturesDelegate(RoamingNetworkCheckpoint                      Checkpoint,
                                                                      IReadOnlyList<RoamingNetworkCommitSignature>  NewSignatures);


    /// <summary>
    /// The checkpoints of a history (SPECIFICATION.md, section 10): one line of signed statements that a commit,
    /// and every commit it follows, is part of the history, signed by the roaming network operator that makes them
    /// and by witnesses that checked them against their own history.
    /// </summary>
    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        private readonly List<RoamingNetworkCheckpoint>                             checkpoints          = [];
        private readonly Dictionary<RoamingNetworkCheckpoint_Id, Int32>             checkpointIndex      = [];

        /// <summary>
        /// The checkpoints taken without their commits checked: the first one of a history started from a snapshot.
        /// </summary>
        private readonly HashSet<RoamingNetworkCheckpoint_Id>                       uncheckedCheckpoints = [];

        #endregion

        #region Properties

        /// <summary>
        /// The keys that sign every checkpoint made here, e.g. the one of the roaming network operator.
        /// </summary>
        public ImmutableArray<RoamingNetworkCommitSigner>  CheckpointSigners  { get; set; } = [];

        /// <summary>
        /// The checkpoints this history holds, in their order.
        /// </summary>
        public IReadOnlyList<RoamingNetworkCheckpoint>     Checkpoints
            => View.Checkpoints;

        /// <summary>
        /// The latest checkpoint this history holds, if any.
        /// </summary>
        public RoamingNetworkCheckpoint?                   LatestCheckpoint
            => View.Checkpoints is { Count: > 0 } checkpoints ? checkpoints[^1] : null;

        #endregion

        #region Events

        /// <summary>
        /// Called for every checkpoint this history takes, made here or taken from another server.
        /// </summary>
        public event OnRoamingNetworkCheckpointDelegate?            OnCheckpoint;

        /// <summary>
        /// Called for every checkpoint this history takes new signatures of, e.g. of a witness.
        /// </summary>
        public event OnRoamingNetworkCheckpointSignaturesDelegate?  OnCheckpointSignatures;

        #endregion


        #region TryMakeCheckpoint(out Checkpoint, out ErrorResponse, CommitId = null, CreatedAt = null)

        /// <summary>
        /// Make the next checkpoint, signed by the CheckpointSigners: of the given commit, or of the latest commit all tips follow.
        /// The commit must follow the commit of the latest checkpoint, and this history must hold all commits of the checkpoint:
        /// the first one of a history is made only where the history holds its genesis.
        /// It names the price statements taken since the latest checkpoint, signed before it (SPECIFICATION.md, section 12).
        /// </summary>
        /// <param name="Checkpoint">The new checkpoint.</param>
        /// <param name="ErrorResponse">Why none was made, e.g. as there is no new commit.</param>
        /// <param name="CommitId">The commit, the latest one all tips follow otherwise.</param>
        /// <param name="CreatedAt">When it is made, now otherwise.</param>
        public Boolean TryMakeCheckpoint([NotNullWhen(true)]  out RoamingNetworkCheckpoint?  Checkpoint,
                                         [NotNullWhen(false)] out String?                    ErrorResponse,
                                         RoamingNetworkCommit_Id?                            CommitId    = null,
                                         DateTimeOffset?                                     CreatedAt   = null)
        {

            Checkpoint = null;

            lock (historyLock)
            {

                if (ClosedError() is String closed)
                {
                    ErrorResponse = closed;
                    return false;
                }

                var commitId = CommitId ?? LatestCommitAllTipsFollow();

                if (!commitIndex.TryGetValue(commitId, out var index))
                {
                    ErrorResponse = $"The commit '{commitId}' is unknown here!";
                    return false;
                }

                var commit  = commits[index];
                var latest  = checkpoints.Count > 0 ? checkpoints[^1] : null;

                if (latest is not null)
                {

                    if (latest.CommitId == commitId)
                    {
                        ErrorResponse = $"The latest checkpoint is of the commit '{commitId}' already!";
                        return false;
                    }

                    if (!Ancestors(commitId).Contains(latest.CommitId))
                    {
                        ErrorResponse = $"The commit '{commitId}' does not follow the commit '{latest.CommitId}' of the latest checkpoint!";
                        return false;
                    }

                }

                if (CommitsOf(commitId, latest?.CommitId) is not IReadOnlyList<RoamingNetworkCommit> commitsOfCheckpoint)
                {
                    ErrorResponse = latest is null
                                        ? "The first checkpoint needs every commit since the genesis, which this history does not hold!"
                                        : "This history does not hold every commit since the latest checkpoint!";
                    return false;
                }

                var createdAt                    = DateTimeOffset.FromUnixTimeMilliseconds((CreatedAt ?? Timestamp.Now).ToUnixTimeMilliseconds());

                // The first checkpoint of an epoch after the first one names the final checkpoint of the one before.
                if (latest is null && epoch.Number > 1 && previousEpoch is null)
                {
                    ErrorResponse = $"The first checkpoint of the epoch {epoch.Number} names the final checkpoint of the epoch before, which this history does not know!";
                    return false;
                }

                var signers                      = CheckpointSigners;

                // Signed with the algorithms of this epoch; the first one of an epoch also with those of the one before.
                foreach (var signer in signers.IsDefault ? [] : signers.AsEnumerable())
                    if (CheckpointSignatureAlgorithmError(latest is null && epoch.Number > 1, signer.Algorithm.Name, $"the checkpoint signer {signer}") is String signerError)
                    {
                        ErrorResponse = signerError;
                        return false;
                    }

                // The price and status statements stay locked until the checkpoint is kept: it names those taken before it.
                lock (priceStatementLock)
                lock (statusStatementLock)
                {

                    var priceStatementsOfCheckpoint   = PriceStatementsForCheckpoint (createdAt);
                    var statusStatementsOfCheckpoint  = StatusStatementsForCheckpoint(createdAt);

                    var checkpoint                    = RoamingNetworkCheckpoint.Create(RoamingNetworkId,
                                                                                        epoch.Number,
                                                                                        latest is null ? 0 : latest.Sequence + 1,
                                                                                        latest?.Id,
                                                                                        commit,
                                                                                        commitsOfCheckpoint,
                                                                                        createdAt,
                                                                                        priceStatementsOfCheckpoint,
                                                                                        null,
                                                                                        latest is null ? previousEpoch : null,
                                                                                        statusStatementsOfCheckpoint);

                    if (!signers.IsDefaultOrEmpty)
                        checkpoint = checkpoint.WithSignatures(signers.Select(signer => signer.Sign(checkpoint)));

                    TakeCheckpoint(checkpoint, priceStatementsOfCheckpoint, statusStatementsOfCheckpoint);

                    Checkpoint                        = checkpoint;

                }

                ErrorResponse  = null;
                return true;

            }

        }

        #endregion

        #region TryAddCheckpoint (Checkpoint, out ErrorResponse, VerifyCheckpointSignature = null, RequiredSignatureRoles = null, PriceStatements = null)

        /// <summary>
        /// Take a checkpoint of another server, after checking it against this history (SPECIFICATION.md, section 10.1):
        /// its commit is held, has its revision and ETags, follows the commit of the latest checkpoint, its commits are the ones
        /// since, it names the latest checkpoint as the one before, every signature is in an algorithm of its epoch, and it is
        /// signed in the required roles by signatures that verify here. It is taken with those only, one of each key and role:
        /// one that does not verify, invalid or by a key not trusted here, is left out, not refused, so that nobody blocks a
        /// checkpoint by adding a signature, and a witness trusted elsewhere and not here keeps none from it (section 10.2).
        /// A checkpoint held already only brings the signatures that verify in addition. A history without checkpoints takes
        /// any one of a commit it holds as its first, e.g. after it started from a snapshot, without checking its commits it
        /// does not hold: a witness does not sign it. The price statements it names are checked when they are given,
        /// TryAddCheckpointPriceStatements(…) takes them later.
        /// </summary>
        /// <param name="Checkpoint">The checkpoint.</param>
        /// <param name="ErrorResponse">Why it was refused.</param>
        /// <param name="VerifyCheckpointSignature">A verifier of checkpoint signatures using trusted keys, required for signed checkpoints.</param>
        /// <param name="RequiredSignatureRoles">The roles a checkpoint must be signed in, e.g. roamingNetworkOperator.</param>
        /// <param name="PriceStatements">The price statements it names, if they are given.</param>
        public Boolean TryAddCheckpoint(RoamingNetworkCheckpoint                     Checkpoint,
                                        [NotNullWhen(false)] out String?             ErrorResponse,
                                        VerifyCheckpointSignatureDelegate?           VerifyCheckpointSignature   = null,
                                        IReadOnlyCollection<String>?                 RequiredSignatureRoles      = null,
                                        IEnumerable<RoamingNetworkPriceStatement>?   PriceStatements             = null,
                                        IEnumerable<RoamingNetworkStatusStatement>?  StatusStatements            = null)
        {

            lock (historyLock)
            {

                if (Checkpoint is null)
                {
                    ErrorResponse = "The given checkpoint must not be null!";
                    return false;
                }

                if (checkpointIndex.ContainsKey(Checkpoint.Id))
                {

                    // Held already: its signatures that do not verify here refuse nothing, as of a new one.
                    if (!TryAddCheckpointSignatures(Checkpoint.Id, Checkpoint.Signatures, VerifyCheckpointSignature, NoneVerifiedRefuses: false, out _, out _, out ErrorResponse))
                        return false;

                    if (PriceStatements is not null && Checkpoint.PriceStatementsSize > 0 &&
                        !TryAddCheckpointPriceStatements(Checkpoint.Id, PriceStatements, out ErrorResponse))
                    {
                        return false;
                    }

                    return StatusStatements is null || Checkpoint.StatusStatementsSize == 0 ||
                           TryAddCheckpointStatusStatements(Checkpoint.Id, StatusStatements, out ErrorResponse);

                }

                if (!CheckCheckpoint(Checkpoint, out ErrorResponse))
                    return false;

                foreach (var signature in Checkpoint.Signatures)
                    if (CheckpointSignatureAlgorithmError(Checkpoint, signature) is String algorithmError)
                    {
                        ErrorResponse = algorithmError;
                        return false;
                    }

                if (!TryVerifyCheckpointSignatures(Checkpoint, Checkpoint.Signatures, VerifyCheckpointSignature, out var verified, out var leftOut, out ErrorResponse))
                    return false;

                foreach (var role in RequiredSignatureRoles ?? [])
                    if (!verified.Any(signature => signature.Role == role))
                    {
                        ErrorResponse = $"The checkpoint '{Checkpoint.Id}' is not signed in the role '{role}' by a signature that verifies here!" +
                                        (leftOut is null ? "" : " " + leftOut);
                        return false;
                    }

                // Held, kept and passed on with the signatures verified here only.
                var checkpoint = Checkpoint.WithSignaturesOnly(verified);

                IReadOnlyList<RoamingNetworkPriceStatement>?  priceStatementsOfCheckpoint  = null;
                IReadOnlyList<RoamingNetworkStatusStatement>? statusStatementsOfCheckpoint = null;

                if (PriceStatements is not null && checkpoint.PriceStatementsSize > 0 &&
                    !CheckCheckpointPriceStatements(checkpoint, PriceStatements, out priceStatementsOfCheckpoint, out ErrorResponse))
                {
                    return false;
                }

                if (StatusStatements is not null && checkpoint.StatusStatementsSize > 0 &&
                    !CheckCheckpointStatusStatements(checkpoint, StatusStatements, out statusStatementsOfCheckpoint, out ErrorResponse))
                {
                    return false;
                }

                lock (priceStatementLock)
                lock (statusStatementLock)
                {
                    TakeCheckpoint(checkpoint, priceStatementsOfCheckpoint, statusStatementsOfCheckpoint);
                }

                ErrorResponse = null;
                return true;

            }

        }

        #endregion

        #region TryAddCheckpointSignatures(CheckpointId, Signatures, VerifyCheckpointSignature, out Checkpoint, out NewSignatures, out ErrorResponse)

        /// <summary>
        /// Add the given signatures to a checkpoint of this history, e.g. of witnesses: those that verify here, one of each key
        /// and role the checkpoint has none of yet. One that does not verify, invalid or by a key not trusted here, is left out
        /// and keeps no other from being added (SPECIFICATION.md, section 10.2). Refused when none of the new ones verifies,
        /// or one is in an algorithm its epoch does not take. The identification of the checkpoint stays the same.
        /// </summary>
        /// <param name="CheckpointId">The identification of the checkpoint.</param>
        /// <param name="Signatures">Signatures of the checkpoint.</param>
        /// <param name="VerifyCheckpointSignature">A verifier of checkpoint signatures using trusted keys, required for new signatures.</param>
        /// <param name="Checkpoint">The checkpoint with all its signatures afterwards.</param>
        /// <param name="NewSignatures">The signatures added now.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public Boolean TryAddCheckpointSignatures(RoamingNetworkCheckpoint_Id                             CheckpointId,
                                                  IEnumerable<RoamingNetworkCommitSignature>              Signatures,
                                                  VerifyCheckpointSignatureDelegate?                      VerifyCheckpointSignature,
                                                  [NotNullWhen(true)]  out RoamingNetworkCheckpoint?      Checkpoint,
                                                  out IReadOnlyList<RoamingNetworkCommitSignature>        NewSignatures,
                                                  [NotNullWhen(false)] out String?                        ErrorResponse)

            => TryAddCheckpointSignatures(CheckpointId,
                                          Signatures,
                                          VerifyCheckpointSignature,
                                          NoneVerifiedRefuses: true,
                                          out Checkpoint,
                                          out NewSignatures,
                                          out ErrorResponse);

        #endregion

        #region (private) TryAddCheckpointSignatures(CheckpointId, Signatures, VerifyCheckpointSignature, NoneVerifiedRefuses, out Checkpoint, out NewSignatures, out ErrorResponse)

        /// <summary>
        /// Add the given signatures that verify here to a checkpoint of this history (TryAddCheckpointSignatures);
        /// when none of the new ones verifies, refused or nothing added, as told.
        /// </summary>
        private Boolean TryAddCheckpointSignatures(RoamingNetworkCheckpoint_Id                             CheckpointId,
                                                   IEnumerable<RoamingNetworkCommitSignature>              Signatures,
                                                   VerifyCheckpointSignatureDelegate?                      VerifyCheckpointSignature,
                                                   Boolean                                                 NoneVerifiedRefuses,
                                                   [NotNullWhen(true)]  out RoamingNetworkCheckpoint?      Checkpoint,
                                                   out IReadOnlyList<RoamingNetworkCommitSignature>        NewSignatures,
                                                   [NotNullWhen(false)] out String?                        ErrorResponse)
        {

            lock (historyLock)
            {

                Checkpoint     = null;
                NewSignatures  = [];

                if (!checkpointIndex.TryGetValue(CheckpointId, out var index))
                {
                    ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here!";
                    return false;
                }

                var checkpoint  = checkpoints[index];

                // Of a key and role the checkpoint has none of yet, each verified: a forged one before a genuine one of the
                // same key and role keeps it from nothing.
                var given       = Signatures.Distinct().
                                             Where(signature => !checkpoint.Signatures.Any(held => held.IsOfTheSameKeyAndRoleAs(signature))).
                                             ToArray();

                if (given.Length == 0)
                {
                    Checkpoint     = checkpoint;
                    ErrorResponse  = null;
                    return true;
                }

                foreach (var signature in given)
                    if (CheckpointSignatureAlgorithmError(checkpoint, signature) is String algorithmError)
                    {
                        ErrorResponse = algorithmError;
                        return false;
                    }

                if (!TryVerifyCheckpointSignatures(checkpoint, given, VerifyCheckpointSignature, out var newSignatures, out var leftOut, out ErrorResponse))
                    return false;

                if (newSignatures.Count == 0)
                {

                    if (NoneVerifiedRefuses)
                    {
                        ErrorResponse = leftOut!;
                        return false;
                    }

                    Checkpoint     = checkpoint;
                    ErrorResponse  = null;
                    return true;

                }

                // Kept before it is shown: a store failing keeps it from the history.
                StoreAppend(RoamingNetworkHistoryLogEntry.ForCheckpointSignatures(CheckpointId, newSignatures));

                checkpoint          = checkpoint.WithSignatures(newSignatures);
                checkpoints[index]  = checkpoint;
                PublishReplacedCheckpoint(index, checkpoint);

                if (!loading && tips.Count > 1)
                    ReevaluateHeadLocked(Timestamp.Now);

                // One failing subscriber must neither fail the signatures nor keep them from the others.
                foreach (var subscriber in OnCheckpointSignatures?.GetInvocationList().Cast<OnRoamingNetworkCheckpointSignaturesDelegate>() ?? [])
                {
                    try
                    {
                        subscriber(checkpoint, newSignatures);
                    }
                    catch
                    { }
                }

                Checkpoint     = checkpoint;
                NewSignatures  = newSignatures;
                ErrorResponse  = null;
                return true;

            }

        }

        #endregion

        #region TryWitness(CheckpointId, Witness, out Checkpoint, out Signature, out ErrorResponse, SignedAt = null)

        /// <summary>
        /// Sign a checkpoint of this history as a witness, e.g. with the role witness, and add the signature to it
        /// (SPECIFICATION.md, section 10.2). Only one this history checked, its commits taken one by one and the price
        /// statements it names: not the first one of a history started from a snapshot. The journal of the witness, kept
        /// beyond this history, refuses another checkpoint of a sequence it signed, one of another line than the one it
        /// signed last of the epoch, which this history must hold, and one of an epoch not starting from the final
        /// checkpoint it signed of the epoch before; it keeps the checkpoint before the signature is given. The signature
        /// is to be sent to the server that made the checkpoint.
        /// </summary>
        /// <param name="CheckpointId">The identification of the checkpoint.</param>
        /// <param name="Witness">The witness: its key and its journal.</param>
        /// <param name="Checkpoint">The checkpoint with the new signature.</param>
        /// <param name="Signature">The new signature.</param>
        /// <param name="ErrorResponse">Why it was not signed.</param>
        /// <param name="SignedAt">When it is signed, now otherwise.</param>
        public Boolean TryWitness(RoamingNetworkCheckpoint_Id                             CheckpointId,
                                  RoamingNetworkWitness                                   Witness,
                                  [NotNullWhen(true)]  out RoamingNetworkCheckpoint?      Checkpoint,
                                  [NotNullWhen(true)]  out RoamingNetworkCommitSignature? Signature,
                                  [NotNullWhen(false)] out String?                        ErrorResponse,
                                  DateTimeOffset?                                         SignedAt   = null)
        {

            lock (historyLock)
            {

                Checkpoint  = null;
                Signature   = null;

                if (Witness is null)
                {
                    ErrorResponse = "The given witness must not be null!";
                    return false;
                }

                if (!checkpointIndex.TryGetValue(CheckpointId, out var index))
                {
                    ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here; a witness signs only checkpoints it checked!";
                    return false;
                }

                if (uncheckedCheckpoints.Contains(CheckpointId))
                {
                    ErrorResponse = $"The commits of the checkpoint '{CheckpointId}' are not checked here, as this history started from a snapshot; a witness signs only checkpoints whose commits it took one by one!";
                    return false;
                }

                if (checkpoints[index].PriceStatementsSize > 0 && PriceStatementsOf(CheckpointId) is null)
                {
                    ErrorResponse = $"The price statements of the checkpoint '{CheckpointId}' are not checked here; a witness signs only checkpoints it checked!";
                    return false;
                }

                if (checkpoints[index].StatusStatementsSize > 0 && StatusStatementsOf(CheckpointId) is null)
                {
                    ErrorResponse = $"The status statements of the checkpoint '{CheckpointId}' are not checked here; a witness signs only checkpoints it checked!";
                    return false;
                }

                var signedAt = SignedAt ?? Timestamp.Now;

                if (!Witness.Journal.TryKeep(checkpoints[index],
                                             checkpointIndex.ContainsKey,
                                             checkpoints[index].PreviousEpoch ?? previousEpoch,
                                             signedAt,
                                             out ErrorResponse))
                {
                    return false;
                }

                var signature = Witness.Signer.Sign(checkpoints[index], signedAt);

                // The witness trusts its own signature: it just made it.
                if (!TryAddCheckpointSignatures(CheckpointId, [ signature ], (checkpoint, sig) => sig == signature, out Checkpoint, out _, out ErrorResponse))
                    return false;

                Signature = signature;
                return true;

            }

        }

        #endregion

        #region TryCoSignCheckpoint(CheckpointId, out Checkpoint, out AddedSignatures, out ErrorResponse, SignedAt = null)

        /// <summary>
        /// Sign a checkpoint of this history with any <see cref="CheckpointSigners"/> that have not signed it yet, e.g.
        /// another holder of the quorum of the roaming network operator co-signing a checkpoint received from a peer
        /// (SPECIFICATION.md, sections 10.2, 10.3 and 10.5).
        /// </summary>
        public Boolean TryCoSignCheckpoint(RoamingNetworkCheckpoint_Id                      CheckpointId,
                                           [NotNullWhen(true)]  out RoamingNetworkCheckpoint?  Checkpoint,
                                           out IReadOnlyList<RoamingNetworkCommitSignature>    AddedSignatures,
                                           [NotNullWhen(false)] out String?                    ErrorResponse,
                                           DateTimeOffset?                                     SignedAt   = null)
        {

            lock (historyLock)
            {

                Checkpoint       = null;
                AddedSignatures  = [];

                var signers = CheckpointSigners;

                if (signers.IsDefaultOrEmpty)
                {
                    ErrorResponse = "This history has no checkpoint signers!";
                    return false;
                }

                if (!checkpointIndex.TryGetValue(CheckpointId, out var index))
                {
                    ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here!";
                    return false;
                }

                var current   = checkpoints[index];
                var signedAt  = SignedAt ?? Timestamp.Now;
                var toAdd     = new List<RoamingNetworkCommitSignature>();

                foreach (var signer in signers)
                {

                    if (current.Signatures.Any(held => held.KeyId == signer.KeyId && held.Role == signer.Role))
                        continue;

                    if (CheckpointSignatureAlgorithmError(current.Sequence == 0 && current.Epoch > 1, signer.Algorithm.Name, $"the checkpoint signer {signer}") is not null)
                        continue;

                    toAdd.Add(signer.Sign(current, signedAt));

                }

                if (toAdd.Count == 0)
                {
                    Checkpoint     = current;
                    ErrorResponse  = null;
                    return true;
                }

                return TryAddCheckpointSignatures(CheckpointId,
                                                  toAdd,
                                                  (_, sig) => toAdd.Contains(sig),
                                                  out Checkpoint,
                                                  out AddedSignatures,
                                                  out ErrorResponse);

            }

        }

        #endregion

        #region VerifyCertifiedOperatorCheckpointSignature(Checkpoint, Signature) / HasOperatorQuorumOnCheckpoint(Checkpoint)

        /// <summary>
        /// Verify a checkpoint signature in the role of the roaming network operator against the certified signing keys (or
        /// signingKeys where no certificates are named) of the operator in the version of the checkpoint's commit.
        /// </summary>
        public Boolean VerifyCertifiedOperatorCheckpointSignature(RoamingNetworkCheckpoint      Checkpoint,
                                                                  RoamingNetworkCommitSignature Signature)
        {

            if (Checkpoint is null || Signature is null || Checkpoint.RoamingNetworkId != RoamingNetworkId)
                return false;

            if (Signature.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                return false;

            lock (historyLock)
            {

                if (!TryGetVersion(Checkpoint.CommitId, out var version, out _) ||
                    version.Operator is not RoamingNetworkOperator op)
                {
                    return false;
                }

                var keys = OperatorPartySigningKeys(op);
                var key  = keys.FirstOrDefault(candidate => candidate.Id == Signature.KeyId);

                return key is not null                                          &&
                       key.MaySign(POIKeyUsages.Party)                          &&
                       key.IsValidAt(Signature.SignedAt)                        &&
                       Checkpoint.VerifySignature(Signature, key.Key, key.Id, out _);

            }

        }

        /// <summary>
        /// Whether the given checkpoint carries the quorum of the operator of the version of its commit, or that version
        /// names no operator with signing keys, so no quorum to ask for: the checkpoints a history compacts to by default
        /// (SPECIFICATION.md, section 10.6).
        /// </summary>
        /// <param name="Checkpoint">A checkpoint.</param>
        internal Boolean CarriesTheOperatorQuorumAskedFor(RoamingNetworkCheckpoint Checkpoint)
        {

            lock (historyLock)
            {

                if (Checkpoint.RoamingNetworkId == RoamingNetworkId                 &&
                    TryGetVersion(Checkpoint.CommitId, out var version, out _)      &&
                    (version.Operator is not RoamingNetworkOperator op || OperatorPartySigningKeys(op).Count == 0))
                {
                    return true;
                }

                return HasOperatorQuorumOnCheckpoint(Checkpoint);

            }

        }

        /// <summary>
        /// Whether the given checkpoint carries valid roamingNetworkOperator signatures of at least minConsensus distinct
        /// holders of the operator in the version of its commit (SPECIFICATION.md, sections 10.2 and 10.5).
        /// </summary>
        public Boolean HasOperatorQuorumOnCheckpoint(RoamingNetworkCheckpoint Checkpoint)
        {

            if (Checkpoint is null || Checkpoint.RoamingNetworkId != RoamingNetworkId)
                return false;

            lock (historyLock)
            {

                if (!TryGetVersion(Checkpoint.CommitId, out var version, out _) ||
                    version.Operator is not RoamingNetworkOperator op)
                {
                    return Checkpoint.Signatures.IsEmpty;
                }

                var keys = OperatorPartySigningKeys(op);

                if (keys.Count == 0)
                    return Checkpoint.Signatures.IsEmpty;

                var holders = new HashSet<String>(StringComparer.Ordinal);

                foreach (var signature in Checkpoint.Signatures)
                {

                    if (signature.Role != RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator)
                        continue;

                    if (keys.FirstOrDefault(candidate => candidate.Id == signature.KeyId) is not POIPublicKey key ||
                        !key.MaySign(POIKeyUsages.Party)                                                          ||
                        !key.IsValidAt(signature.SignedAt)                                                        ||
                        !Checkpoint.VerifySignature(signature, key.Key, key.Id, out _))
                    {
                        continue;
                    }

                    holders.Add(key.HolderOrUnnamed);

                }

                return holders.Count >= op.MinConsensus;

            }

        }

        #endregion

        #region TryGetCheckpoint(CheckpointId, out Checkpoint)

        /// <summary>
        /// Try to return the given checkpoint.
        /// </summary>
        public Boolean TryGetCheckpoint(RoamingNetworkCheckpoint_Id                         CheckpointId,
                                        [NotNullWhen(true)] out RoamingNetworkCheckpoint?   Checkpoint)
        {

            var view = View;

            if (view.CheckpointIndex.TryGetValue(CheckpointId, out var index))
            {
                Checkpoint = view.Checkpoints[index];
                return true;
            }

            Checkpoint = null;
            return false;

        }

        #endregion

        #region GetCheckpointsSince(Sequence = null, MaxCount = DefaultMaxCommits)

        /// <summary>
        /// The checkpoints after the given sequence, all without one, in their order, at most the given number.
        /// </summary>
        /// <param name="Sequence">The sequence of the latest checkpoint the caller holds.</param>
        /// <param name="MaxCount">The maximum number of checkpoints to return.</param>
        public IReadOnlyList<RoamingNetworkCheckpoint> GetCheckpointsSince(UInt64?  Sequence   = null,
                                                                           Int32    MaxCount   = DefaultMaxCommits)
        {

            return [ .. View.Checkpoints.Where(checkpoint => !Sequence.HasValue || checkpoint.Sequence > Sequence.Value).
                                         Take (Math.Max(0, MaxCount)) ];

        }

        #endregion

        #region TryGetCommitProof(CommitId, out Proof, out ErrorResponse, CheckpointId = null)

        /// <summary>
        /// The proof that the given commit is one of the commits of a checkpoint (SPECIFICATION.md, section 10.4):
        /// of the given checkpoint, or of the first one whose commits include it.
        /// Read without the lock, from the view and the archive.
        /// </summary>
        /// <param name="CommitId">The commit.</param>
        /// <param name="Proof">The proof.</param>
        /// <param name="ErrorResponse">Why there is none, e.g. as no checkpoint includes the commit yet.</param>
        /// <param name="CheckpointId">The checkpoint, the first one including the commit otherwise.</param>
        public Boolean TryGetCommitProof(RoamingNetworkCommit_Id                                  CommitId,
                                         [NotNullWhen(true)]  out RoamingNetworkCheckpointProof?  Proof,
                                         [NotNullWhen(false)] out String?                         ErrorResponse,
                                         RoamingNetworkCheckpoint_Id?                             CheckpointId   = null)
        {

            Proof = null;

            var view             = View;
            var checkpointsHeld  = view.Checkpoints;

            // A commit held is proved from the commits held, else, or e.g. when it is the root of the history and its
            // checkpoint covers commits dropped when compacting, from the segment of the archive holding it.
            var lookups = new List<Func<RoamingNetworkCommit_Id, RoamingNetworkCommit?>>();

            if (view.CommitIndex.ContainsKey(CommitId))
                lookups.Add(view.Lookup);

            if (TryGetArchiveLookupOf(CommitId, out var archiveLookup))
                lookups.Add(archiveLookup);

            if (lookups.Count == 0)
            {
                ErrorResponse = $"The commit '{CommitId}' is unknown here!";
                return false;
            }

            foreach (var lookup in lookups)
            for (var position = 0; position < checkpointsHeld.Count; position++)
            {

                var checkpoint = checkpointsHeld[position];

                if (CheckpointId.HasValue && checkpoint.Id != CheckpointId.Value)
                    continue;

                var previous = position > 0 && checkpointsHeld[position - 1].Sequence + 1 == checkpoint.Sequence
                                   ? checkpointsHeld[position - 1].CommitId
                                   : (RoamingNetworkCommit_Id?) null;

                if (checkpoint.Sequence > 0 && previous is null)
                    continue;

                if (CommitsOf(lookup, checkpoint.CommitId, previous) is not IReadOnlyList<RoamingNetworkCommit> commitsOfCheckpoint)
                    continue;

                var leafIndex = -1;

                for (var i = 0; i < commitsOfCheckpoint.Count; i++)
                    if (commitsOfCheckpoint[i].Id == CommitId)
                    {
                        leafIndex = i;
                        break;
                    }

                if (leafIndex < 0)
                    continue;

                var commit = commitsOfCheckpoint[leafIndex];

                Proof = new RoamingNetworkCheckpointProof(checkpoint.Id,
                                                          commit.Id,
                                                          commit.ETags,
                                                          commit.Revision,
                                                          (UInt64) leafIndex,
                                                          (UInt64) commitsOfCheckpoint.Count,
                                                          POIMerkleTree.AuditPathOfLeafHashes(checkpoint.IdentificationHash,
                                                                                              [ .. commitsOfCheckpoint.Select(commitOfCheckpoint => POIMerkleTree.LeafHash(checkpoint.IdentificationHash, RoamingNetworkCheckpoint.Leaf(commitOfCheckpoint))) ],
                                                                                              leafIndex));

                ErrorResponse = null;
                return true;

            }

            ErrorResponse = CheckpointId.HasValue
                                ? $"The commit '{CommitId}' is not one of the commits of the checkpoint '{CheckpointId}' here!"
                                : $"No checkpoint here includes the commit '{CommitId}' yet!";

            return false;

        }

        #endregion

        #region TryGetCheckpointSnapshotJSON(CheckpointId, out Snapshot, out ErrorResponse)

        /// <summary>
        /// A snapshot of the version of the commit of the given checkpoint, with the checkpoint, without runtime status:
        /// where a server or client joins from (SPECIFICATION.md, section 10.5).
        /// Read without the lock: a version not kept is calculated again for the reader, and kept as the one calculated last.
        /// </summary>
        public Boolean TryGetCheckpointSnapshotJSON(RoamingNetworkCheckpoint_Id         CheckpointId,
                                                    [NotNullWhen(true)]  out JObject?   Snapshot,
                                                    [NotNullWhen(false)] out String?    ErrorResponse)
        {

            Snapshot = null;

            var view = View;

            if (!view.CheckpointIndex.TryGetValue(CheckpointId, out var index))
            {
                ErrorResponse = $"The checkpoint '{CheckpointId}' is unknown here!";
                return false;
            }

            var checkpoint = view.Checkpoints[index];

            if (!view.TryGetCommit(checkpoint.CommitId, out var commit) ||
                !TryGetVersion(view, checkpoint.CommitId, out var version, out ErrorResponse))
            {
                ErrorResponse = $"The commit of the checkpoint '{CheckpointId}' is no longer held here!";
                return false;
            }

            Snapshot = SnapshotJSON(commit, version, StatusOf: null);
            Snapshot.Add(PropertyKeys.Checkpoint, checkpoint.ToJSON(Embedded: true));

            ErrorResponse = null;
            return true;

        }

        #endregion


        #region (static) TryFromCheckpointSnapshot(Snapshot, out History, out ErrorResponse, VerifyCheckpointSignature = null, RequiredSignatureRoles = null, PriceStatements = null, Limits = null)

        /// <summary>
        /// Try to start a history from the snapshot of a checkpoint of another server, as TryGetCheckpointSnapshotJSON writes
        /// it (SPECIFICATION.md, section 10.5): the version of the commit of the checkpoint, which must lead to its ETags, and
        /// the checkpoint, whose signatures must be valid and of the required roles. The history begins its line of
        /// checkpoints with it, takes the price statements it names when they are given, and the commits since from there.
        /// A runtime status of the snapshot is not taken: the version is not the head.
        /// </summary>
        /// <param name="Snapshot">The snapshot of a checkpoint: { commit, roamingNetwork, effectiveLastChanges?, checkpoint }.</param>
        /// <param name="History">The new history.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="VerifyCheckpointSignature">A verifier of checkpoint signatures using trusted keys, required for a signed checkpoint.</param>
        /// <param name="RequiredSignatureRoles">The roles the checkpoint must be signed in, e.g. roamingNetworkOperator.</param>
        /// <param name="PriceStatements">The price statements the checkpoint names, if they are given.</param>
        /// <param name="Limits">Optional limits for the change set of the commit, the default ones otherwise.</param>
        public static Boolean TryFromCheckpointSnapshot(JObject                                          Snapshot,
                                                        [NotNullWhen(true)]  out RoamingNetworkHistory?  History,
                                                        [NotNullWhen(false)] out String?                 ErrorResponse,
                                                        VerifyCheckpointSignatureDelegate?               VerifyCheckpointSignature   = null,
                                                        IReadOnlyCollection<String>?                     RequiredSignatureRoles      = null,
                                                        IEnumerable<RoamingNetworkPriceStatement>?       PriceStatements             = null,
                                                        RoamingNetworkChangeSetLimits?                   Limits                      = null,
                                                        IEnumerable<RoamingNetworkStatusStatement>?      StatusStatements            = null)
        {

            History = null;

            if (Snapshot?[PropertyKeys.Checkpoint] is not JObject checkpointJSON)
            {
                ErrorResponse = "The snapshot of a checkpoint needs its checkpoint!";
                return false;
            }

            if (!RoamingNetworkCheckpoint.TryParse(checkpointJSON, out var checkpoint, out var checkpointError))
            {
                ErrorResponse = "Invalid checkpoint of the snapshot: " + checkpointError;
                return false;
            }

            // The version and its commit only: a runtime status would be the one of another version.
            var version = new JObject(
                              new JProperty(PropertyKeys.Commit,          Snapshot[PropertyKeys.Commit]),
                              new JProperty(PropertyKeys.RoamingNetwork,  Snapshot[PropertyKeys.RoamingNetwork])
                          );

            if (Snapshot[PropertyKeys.EffectiveLastChanges] is JToken effectiveLastChanges)
                version.Add(PropertyKeys.EffectiveLastChanges, effectiveLastChanges);

            if (Snapshot[EpochJSONProperty] is JToken epochOfSnapshot)
                version.Add(EpochJSONProperty, epochOfSnapshot);

            if (Snapshot[KeyStatementsJSONProperty] is JToken keyStatementsOfSnapshot)
                version.Add(KeyStatementsJSONProperty, keyStatementsOfSnapshot);

            if (!TryFromSnapshot(version, out var history, out var snapshotError, Limits))
            {
                ErrorResponse = "Invalid snapshot of the checkpoint: " + snapshotError;
                return false;
            }

            var commit = history.Head.Commit;

            if (commit.Id != checkpoint.CommitId || commit.Revision != checkpoint.Revision || !commit.ETags.SequenceEqual(checkpoint.ETags))
            {
                ErrorResponse = $"The snapshot is not the version of the commit '{checkpoint.CommitId}' of its checkpoint, with its revision and ETags!";
                return false;
            }

            if (!history.TryAddCheckpoint(checkpoint, out var addError, VerifyCheckpointSignature, RequiredSignatureRoles, PriceStatements, StatusStatements))
            {
                ErrorResponse = "The checkpoint of the snapshot can not be taken: " + addError;
                return false;
            }

            History        = history;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region (static) TryFromCheckpointSnapshot(Text,     out History, out ErrorResponse, VerifyCheckpointSignature = null, RequiredSignatureRoles = null, PriceStatements = null, Limits = null)

        /// <summary>
        /// Try to start a history from the JSON text of the snapshot of a checkpoint of another server, e.g. of
        /// GET ~/RNs/{RN_Id}/history/checkpoints/{checkpointId}/snapshot. Dates stay text, so signed values keep their exact
        /// representation.
        /// </summary>
        /// <param name="Text">The JSON text of the snapshot of a checkpoint.</param>
        /// <param name="History">The new history.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="VerifyCheckpointSignature">A verifier of checkpoint signatures using trusted keys, required for a signed checkpoint.</param>
        /// <param name="RequiredSignatureRoles">The roles the checkpoint must be signed in, e.g. roamingNetworkOperator.</param>
        /// <param name="PriceStatements">The price statements the checkpoint names, if they are given.</param>
        /// <param name="Limits">Optional limits for the change set of the commit, the default ones otherwise.</param>
        public static Boolean TryFromCheckpointSnapshot(String                                           Text,
                                                        [NotNullWhen(true)]  out RoamingNetworkHistory?  History,
                                                        [NotNullWhen(false)] out String?                 ErrorResponse,
                                                        VerifyCheckpointSignatureDelegate?               VerifyCheckpointSignature   = null,
                                                        IReadOnlyCollection<String>?                     RequiredSignatureRoles      = null,
                                                        IEnumerable<RoamingNetworkPriceStatement>?       PriceStatements             = null,
                                                        RoamingNetworkChangeSetLimits?                   Limits                      = null,
                                                        IEnumerable<RoamingNetworkStatusStatement>?      StatusStatements            = null)
        {

            History = null;

            try
            {

                if (POIJSON.Read(Text) is not JObject snapshot)
                {
                    ErrorResponse = "The given JSON text must be a JSON object!";
                    return false;
                }

                return TryFromCheckpointSnapshot(snapshot,
                                                 out History,
                                                 out ErrorResponse,
                                                 VerifyCheckpointSignature,
                                                 RequiredSignatureRoles,
                                                 PriceStatements,
                                                 Limits,
                                                 StatusStatements);

            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }

        }

        #endregion


        #region (private) CheckCheckpoint(Checkpoint, out ErrorResponse)

        /// <summary>
        /// Check a checkpoint of another server against this history, while it is locked (SPECIFICATION.md, section 10.1).
        /// </summary>
        private Boolean CheckCheckpoint(RoamingNetworkCheckpoint          Checkpoint,
                                        [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (Checkpoint.RoamingNetworkId != RoamingNetworkId)
            {
                ErrorResponse = $"The checkpoint is for the roaming network '{Checkpoint.RoamingNetworkId}', not for '{RoamingNetworkId}'!";
                return false;
            }

            if (Checkpoint.Epoch != epoch.Number)
            {
                ErrorResponse = $"The checkpoint is of the epoch {Checkpoint.Epoch}, but this history is of the epoch {epoch.Number}!";
                return false;
            }

            if (Checkpoint.IdentificationHash != epoch.Profiles.IdentificationHash)
            {
                ErrorResponse = $"The checkpoint is identified with {Checkpoint.IdentificationHash.ToText()}, but the epoch {epoch.Number} with {epoch.Profiles.IdentificationHash.ToText()}!";
                return false;
            }

            if (ClosedError() is String closed)
            {
                ErrorResponse = closed;
                return false;
            }

            if (Checkpoint.PreviousEpoch is not null && previousEpoch is not null && !Checkpoint.PreviousEpoch.Equals(previousEpoch))
            {
                // The same final checkpoint with other ETags is told as such, not by naming one id twice (the epoch number of the
                // link is the one before the checkpoint's, which is this history's).
                ErrorResponse = Checkpoint.PreviousEpoch.CheckpointId == previousEpoch.CheckpointId
                                    ? $"The checkpoint names the final checkpoint '{Checkpoint.PreviousEpoch.CheckpointId}' of the epoch before with other ETags than this epoch starts from!"
                                    : $"The checkpoint names the final checkpoint '{Checkpoint.PreviousEpoch.CheckpointId}' of the epoch before, but this epoch starts from '{previousEpoch.CheckpointId}'!";
                return false;
            }

            var latest = checkpoints.Count > 0 ? checkpoints[^1] : null;

            if (latest is not null)
            {

                if (Checkpoint.Sequence <= latest.Sequence)
                {
                    ErrorResponse = $"This history has another checkpoint of the sequence {Checkpoint.Sequence}: two checkpoints of one sequence are a split view!";
                    return false;
                }

                if (Checkpoint.Sequence != latest.Sequence + 1 || Checkpoint.PreviousId != latest.Id)
                {
                    ErrorResponse = $"The checkpoint does not follow the latest checkpoint '{latest.Id}' of the sequence {latest.Sequence} here!";
                    return false;
                }

            }

            if (!commitIndex.TryGetValue(Checkpoint.CommitId, out var index))
            {
                ErrorResponse = $"The commit '{Checkpoint.CommitId}' of the checkpoint is unknown here!";
                return false;
            }

            var commit = commits[index];

            if (commit.Revision != Checkpoint.Revision || !commit.ETags.SequenceEqual(Checkpoint.ETags))
            {
                ErrorResponse = "The revision or the ETags of the checkpoint are not those of its commit!";
                return false;
            }

            // A final checkpoint may name the commit of the checkpoint before: its commits are then that commit alone.
            var finalOfTheSameCommit = Checkpoint.IsFinal && latest?.CommitId == Checkpoint.CommitId;

            if (latest is not null && !finalOfTheSameCommit &&
               (latest.CommitId == Checkpoint.CommitId || !Ancestors(Checkpoint.CommitId).Contains(latest.CommitId)))
            {
                ErrorResponse = $"The commit of the checkpoint does not follow the commit '{latest.CommitId}' of the latest checkpoint!";
                return false;
            }

            IReadOnlyList<RoamingNetworkCommit>? expectedCommits = finalOfTheSameCommit
                                                                       ? [ commit ]
                                                                       : CommitsOf(Checkpoint.CommitId, latest?.CommitId);

            if (expectedCommits is IReadOnlyList<RoamingNetworkCommit> commitsOfCheckpoint)
            {

                if ((UInt64) commitsOfCheckpoint.Count != Checkpoint.CommitsSize ||
                    RoamingNetworkCheckpoint.CommitsRootOf(commitsOfCheckpoint, Checkpoint.IdentificationHash) != Checkpoint.CommitsRoot)
                {
                    ErrorResponse = "The commits of the checkpoint are not the commits since the latest checkpoint here!";
                    return false;
                }

            }

            // Only the first checkpoint of a history that started from a snapshot can not be checked completely.
            else if (latest is not null)
            {
                ErrorResponse = "This history does not hold every commit of the checkpoint!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) TryVerifyCheckpointSignatures(Checkpoint, Signatures, VerifyCheckpointSignature, out Verified, out LeftOut, out ErrorResponse)

        /// <summary>
        /// Those of the given signatures of the given checkpoint that verify with the given verifier, by keys it trusts, the
        /// first one of each key and role that does: a twin of one, or another one of its key and role, adds nothing. One that
        /// does not verify, invalid or by a key not trusted here, is left out, not refused (SPECIFICATION.md, section 10.2),
        /// and why the first one was left out is told. Without a verifier, signatures are not taken unchecked: refused.
        /// </summary>
        private static Boolean TryVerifyCheckpointSignatures(RoamingNetworkCheckpoint                            Checkpoint,
                                                             IReadOnlyCollection<RoamingNetworkCommitSignature>  Signatures,
                                                             VerifyCheckpointSignatureDelegate?                  VerifyCheckpointSignature,
                                                             out List<RoamingNetworkCommitSignature>             Verified,
                                                             out String?                                         LeftOut,
                                                             [NotNullWhen(false)] out String?                    ErrorResponse)
        {

            Verified  = [];
            LeftOut   = null;

            if (Signatures.Count == 0)
            {
                ErrorResponse = null;
                return true;
            }

            if (VerifyCheckpointSignature is null)
            {
                ErrorResponse = $"The checkpoint '{Checkpoint.Id}' is signed, but there is no verifier of checkpoint signatures!";
                return false;
            }

            foreach (var signature in Signatures)
            {

                if (Verified.Any(verified => verified.IsOfTheSameKeyAndRoleAs(signature)))
                    continue;

                if (VerifyCheckpointSignature(Checkpoint, signature))
                    Verified.Add(signature);

                else
                    LeftOut ??= $"The signature of the checkpoint '{Checkpoint.Id}' by {signature} is invalid, or its key is not trusted!";

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private) TakeCheckpoint(Checkpoint, PriceStatements = null)

        /// <summary>
        /// Take the given checkpoint, while the history and its price statements are locked: keep it in the store, with the
        /// price statements it names when they are given, hold it, and announce it. The price statements signed before it
        /// are no longer those for the next checkpoint.
        /// </summary>
        private void TakeCheckpoint(RoamingNetworkCheckpoint                       Checkpoint,
                                    IReadOnlyList<RoamingNetworkPriceStatement>?   PriceStatements    = null,
                                    IReadOnlyList<RoamingNetworkStatusStatement>?  StatusStatements   = null)
        {

            // Kept before it is shown: a store failing keeps it from the history.
            StoreAppend(RoamingNetworkHistoryLogEntry.ForCheckpoint(Checkpoint));

            if (PriceStatements is not null && Checkpoint.PriceStatementsSize > 0)
                StoreAppend(RoamingNetworkHistoryLogEntry.ForCheckpointPriceStatements(Checkpoint.Id, PriceStatements));

            if (StatusStatements is not null && Checkpoint.StatusStatementsSize > 0)
                StoreAppend(RoamingNetworkHistoryLogEntry.ForCheckpointStatusStatements(Checkpoint.Id, StatusStatements));

            if (TakenUnchecked(Checkpoint))
                uncheckedCheckpoints.Add(Checkpoint.Id);

            checkpointIndex[Checkpoint.Id] = checkpoints.Count;
            checkpoints.Add(Checkpoint);
            PublishAddedCheckpoint(Checkpoint);

            if (PriceStatements is not null && Checkpoint.PriceStatementsSize > 0)
                TakeCheckpointPriceStatements(Checkpoint.Id, PriceStatements);

            if (StatusStatements is not null && Checkpoint.StatusStatementsSize > 0)
                TakeCheckpointStatusStatements(Checkpoint.Id, StatusStatements);

            PrunePendingPriceStatements (Checkpoint);
            PrunePendingStatusStatements(Checkpoint);

            previousEpoch ??= Checkpoint.PreviousEpoch;

            if (!loading && tips.Count > 1)
                ReevaluateHeadLocked(Timestamp.Now);

            // One failing subscriber must neither fail the checkpoint nor keep it from the others.
            foreach (var subscriber in OnCheckpoint?.GetInvocationList().Cast<OnRoamingNetworkCheckpointDelegate>() ?? [])
            {
                try
                {
                    subscriber(Checkpoint);
                }
                catch
                { }
            }

        }

        #endregion

        #region (private) TakeStoredCheckpoint(Checkpoint)

        /// <summary>
        /// Take a checkpoint of the store while loading: it was checked before it was kept, also one of commits dropped since.
        /// </summary>
        private void TakeStoredCheckpoint(RoamingNetworkCheckpoint Checkpoint)
        {

            if (checkpointIndex.ContainsKey(Checkpoint.Id))
                return;

            // Whether its commits were checked is told as it was when it was taken, or more strictly after a compaction.
            if (TakenUnchecked(Checkpoint))
                uncheckedCheckpoints.Add(Checkpoint.Id);

            checkpointIndex[Checkpoint.Id] = checkpoints.Count;
            checkpoints.Add(Checkpoint);
            PublishAddedCheckpoint(Checkpoint);

            lock (priceStatementLock)
            {
                PrunePendingPriceStatements(Checkpoint);
            }

            lock (statusStatementLock)
            {
                PrunePendingStatusStatements(Checkpoint);
            }

            previousEpoch ??= Checkpoint.PreviousEpoch;

            if (!loading && tips.Count > 1)
                ReevaluateHeadLocked(Timestamp.Now);

        }

        #endregion

        #region (private) TakenUnchecked(Checkpoint)

        /// <summary>
        /// Whether the given checkpoint, taken next, is taken without its commits checked: the first one of a history that
        /// does not hold every commit since the genesis of its epoch, e.g. one started from a snapshot (SPECIFICATION.md,
        /// section 10.1). Every later one is checked against the commits since the one before.
        /// </summary>
        private Boolean TakenUnchecked(RoamingNetworkCheckpoint Checkpoint)

            => checkpoints.Count == 0 && CommitsOf(Checkpoint.CommitId, null) is null;

        #endregion

        #region (private) TakeStoredCheckpointSignatures(CheckpointId, Signatures)

        private void TakeStoredCheckpointSignatures(RoamingNetworkCheckpoint_Id                   CheckpointId,
                                                    IReadOnlyList<RoamingNetworkCommitSignature>  Signatures)
        {

            if (checkpointIndex.TryGetValue(CheckpointId, out var index))
            {
                checkpoints[index] = checkpoints[index].WithSignatures(Signatures);
                PublishReplacedCheckpoint(index, checkpoints[index]);
            }

        }

        #endregion

        #region (private) CheckpointLogEntries()

        /// <summary>
        /// The log entries of all checkpoints, with their signatures and the price statements they name, and of the other
        /// price statements held, e.g. for a compacted log: those for the next checkpoint after the checkpoints.
        /// </summary>
        private IEnumerable<RoamingNetworkHistoryLogEntry> CheckpointLogEntries()
        {

            var (beforePrice,  afterPrice)   = PriceStatementLogEntries();
            var (beforeStatus, afterStatus)  = StatusStatementLogEntries();
            var entries                      = new List<RoamingNetworkHistoryLogEntry>(beforePrice.Count + beforeStatus.Count);
            entries.AddRange(beforePrice);
            entries.AddRange(beforeStatus);

            foreach (var checkpoint in checkpoints)
            {

                entries.Add(RoamingNetworkHistoryLogEntry.ForCheckpoint(checkpoint));

                if (PriceStatementsOf(checkpoint.Id) is IReadOnlyList<RoamingNetworkPriceStatement> priceStatementsOfCheckpoint)
                    entries.Add(RoamingNetworkHistoryLogEntry.ForCheckpointPriceStatements(checkpoint.Id, priceStatementsOfCheckpoint));

                if (StatusStatementsOf(checkpoint.Id) is IReadOnlyList<RoamingNetworkStatusStatement> statusStatementsOfCheckpoint)
                    entries.Add(RoamingNetworkHistoryLogEntry.ForCheckpointStatusStatements(checkpoint.Id, statusStatementsOfCheckpoint));

            }

            entries.AddRange(afterPrice);
            entries.AddRange(afterStatus);

            return entries;

        }

        #endregion

        #region (private) CheckpointCommitIds()

        /// <summary>
        /// The commits of the checkpoints, the only ones a history with checkpoints compacts to.
        /// </summary>
        private HashSet<RoamingNetworkCommit_Id> CheckpointCommitIds()

            => [ .. checkpoints.Select(checkpoint => checkpoint.CommitId) ];

        #endregion

        #region (private) CommitsOf(CommitId, PreviousCommitId)

        /// <summary>
        /// The commits of a checkpoint of the given commit, in their order: the commit and every commit it follows,
        /// that the commit of the previous checkpoint neither is nor follows; null when this history does not hold all of them.
        /// </summary>
        private IReadOnlyList<RoamingNetworkCommit>? CommitsOf(RoamingNetworkCommit_Id   CommitId,
                                                               RoamingNetworkCommit_Id?  PreviousCommitId)

            => CommitsOf(HeldLookup, CommitId, PreviousCommitId);


        /// <summary>
        /// The commits of a checkpoint of the given commit, as the given lookup finds them, e.g. in a segment of the archive.
        /// </summary>
        private static IReadOnlyList<RoamingNetworkCommit>? CommitsOf(Func<RoamingNetworkCommit_Id, RoamingNetworkCommit?>  Lookup,
                                                                      RoamingNetworkCommit_Id                               CommitId,
                                                                      RoamingNetworkCommit_Id?                              PreviousCommitId)
        {

            if (Lookup(CommitId) is null)
                return null;

            var included  = AncestorsOf(Lookup, CommitId);
            var excluded  = PreviousCommitId.HasValue ? AncestorsOf(Lookup, PreviousCommitId.Value) : new HashSet<RoamingNetworkCommit_Id>();

            if (PreviousCommitId.HasValue && !excluded.Contains(PreviousCommitId.Value))
                return null;

            included.ExceptWith(excluded);

            var commitsOfCheckpoint = included.Select(commitId => Lookup(commitId)!).ToList();

            // Complete: every parent is one of them, or one the previous checkpoint covers; the first one starts at the genesis.
            foreach (var commit in commitsOfCheckpoint)
                foreach (var parentId in commit.ParentIds)
                    if (!included.Contains(parentId) && !excluded.Contains(parentId))
                        return null;

            if (!PreviousCommitId.HasValue && !commitsOfCheckpoint.Any(commit => commit.ParentIds.IsDefaultOrEmpty))
                return null;

            return RoamingNetworkCheckpoint.InOrder(commitsOfCheckpoint);

        }

        #endregion

        #region (private) HeldLookup(CommitId)

        /// <summary>
        /// The commit this history holds, if it does, while it is locked.
        /// </summary>
        private RoamingNetworkCommit? HeldLookup(RoamingNetworkCommit_Id CommitId)

            => commitIndex.TryGetValue(CommitId, out var index)
                   ? commits[index]
                   : null;

        #endregion

        #region (private static) AncestorsOf(Lookup, CommitId)

        /// <summary>
        /// The given commit and all its ancestors the given lookup finds.
        /// </summary>
        private static HashSet<RoamingNetworkCommit_Id> AncestorsOf(Func<RoamingNetworkCommit_Id, RoamingNetworkCommit?>  Lookup,
                                                                    RoamingNetworkCommit_Id                               CommitId)
        {

            var ancestors  = new HashSet<RoamingNetworkCommit_Id>();
            var pending    = new Stack<RoamingNetworkCommit_Id>([ CommitId ]);

            while (pending.TryPop(out var commitId))
                if (!ancestors.Contains(commitId) && Lookup(commitId) is RoamingNetworkCommit commit)
                {
                    ancestors.Add(commitId);
                    foreach (var parentId in commit.ParentIds)
                        pending.Push(parentId);
                }

            return ancestors;

        }

        #endregion

        #region (private) LatestCommitAllTipsFollow()

        /// <summary>
        /// The latest commit all active tips follow: the head while there is one active tip; abandoned conflicting branches
        /// behind the latest checkpoint or with lower quorum-anchored revision than the head do not hold checkpoints back
        /// (SPECIFICATION.md, sections 5.3 and 10.3).
        /// </summary>
        private RoamingNetworkCommit_Id LatestCommitAllTipsFollow()
        {

            var latestCheckpointCommit = checkpoints.Count > 0 && commitIndex.ContainsKey(checkpoints[^1].CommitId)
                                             ? checkpoints[^1].CommitId
                                             : (RoamingNetworkCommit_Id?) null;

            var now                    = Timestamp.Now;
            var headTip                = tips[0];
            var headQuorumRevision     = QuorumAnchoredRevisionOf(headTip, now);
            HashSet<RoamingNetworkCommit_Id>? common = null;

            foreach (var tip in tips)
            {

                var ancestors = Ancestors(tip);

                if (tip != headTip)
                {

                    if (latestCheckpointCommit.HasValue && !ancestors.Contains(latestCheckpointCommit.Value))
                        continue;

                    if (CompareQuorumRank(QuorumAnchoredRevisionOf(tip, now), headQuorumRevision) < 0)
                        continue;

                }

                if (common is null) common = ancestors;
                else                common.IntersectWith(ancestors);

            }

            return (common ?? Ancestors(headTip)).
                       Select (commitId => commits[commitIndex[commitId]]).
                       OrderByDescending(commit => commit.Revision).
                       ThenBy (commit => commit.Id.ToString(), StringComparer.Ordinal).
                       First().Id;

        }

        #endregion

    }

}

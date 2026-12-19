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

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// A delegate verifying one signature of a commit with a trusted key,
    /// e.g. by resolving the key of its key identification and calling VerifySignature.
    /// The key must be one trusted for the role and the signer the signature names: the roles a commit must be signed in
    /// are counted as its verified signatures name them (example A4).
    /// The keys of the roaming network are looked up in the given version, the one the commit leads to: for the head commit
    /// of a snapshot the version of the snapshot, for a commit appended the version calculated for it, for signatures added
    /// later to a commit held the version of that commit. A snapshot has only the version of its head,
    /// and an attestation is checked in the version it attests, too.
    /// </summary>
    /// <param name="Commit">The signed commit.</param>
    /// <param name="Version">The version of the roaming network the commit leads to.</param>
    /// <param name="Signature">One of its signatures.</param>
    public delegate Boolean VerifyCommitSignatureDelegate(RoamingNetworkCommit           Commit,
                                                          RoamingNetwork                 Version,
                                                          RoamingNetworkCommitSignature  Signature);


    public sealed partial class RoamingNetworkCommit
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the signature input of a commit signature covering every signature of the change set of
        /// its commit, in the order the commit holds them (commitSignature/v1).
        /// </summary>
        public const String SignatureContext    = RoamingNetworkCommitSignature.JSONLDContext;

        /// <summary>
        /// The JSON-LD context of the signature input of a commit signature naming the signatures of the change set it
        /// covers (commitSignature/v2).
        /// </summary>
        public const String SignatureContextV2  = RoamingNetworkCommitSignature.JSONLDContextV2;

        #endregion


        #region NamesChangeSetSignatures

        /// <summary>
        /// Whether a signature made of this commit names the signatures of its change set it covers (commitSignature/v2):
        /// the commit of a change set, which is signed; neither a genesis commit, which has no change set, nor a merge,
        /// whose change set is never signed.
        /// </summary>
        public Boolean NamesChangeSetSignatures
            => ChangeSet is not null && !IsMerge;

        #endregion

        #region TakesChangeSetSignatures

        /// <summary>
        /// Whether this commit may take further signatures of its change set (WithChangeSetSignatures): it is the commit of
        /// a change set, and none of its signatures covers every signature of its change set as it holds them
        /// (commitSignature/v1), which would no longer check (SPECIFICATION.md, section 5.4).
        /// </summary>
        public Boolean TakesChangeSetSignatures
            => NamesChangeSetSignatures &&
               Signatures.All(signature => signature.ChangeSetSignatures is not null);

        #endregion

        #region WithChangeSetSignatures(ChangeSetSignatures)

        /// <summary>
        /// Return this commit with the given signatures of its change set added where it lacks a signature of their key,
        /// the first of each key, in their order: the first signature of its change set first, the others by their keys
        /// (ordinal). The identification stays the same, and so do its signatures, each covering the ones it names
        /// (SPECIFICATION.md, section 5.4). Unless it takes none (TakesChangeSetSignatures), or there is none new.
        /// </summary>
        /// <param name="ChangeSetSignatures">Signatures of the change set of this commit, checked already.</param>
        public RoamingNetworkCommit WithChangeSetSignatures(IEnumerable<RoamingNetworkChangeSetSignature> ChangeSetSignatures)
        {

            if (ChangeSet is null || !TakesChangeSetSignatures)
                return this;

            var held = ChangeSet.Signatures.ToList();

            foreach (var signature in ChangeSetSignatures)
                if (!held.Any(heldSignature => heldSignature.KeyId == signature.KeyId))
                    held.Add(signature);

            if (held.Count == ChangeSet.Signatures.Length)
                return this;

            return new RoamingNetworkCommit(ParentIds,
                                            RoamingNetworkId,
                                            Revision,
                                            ETags,
                                            ChangeSet.WithSignatures(InChangeSetSignatureOrder(held)),
                                            Epoch,
                                            IdentificationHash,
                                            Profiles,
                                            Signatures);

        }

        #endregion

        #region (static) InChangeSetSignatureOrder(Signatures)

        /// <summary>
        /// The given signatures of a change set in the order a commit holds them, gathered from several servers or while it
        /// waited: the first one, of whoever gave it to be signed, first, the others ordered by their keys (ordinal), so
        /// that servers holding the same signatures hold them in the same order (SPECIFICATION.md, section 5.4).
        /// </summary>
        /// <param name="Signatures">Signatures of a change set.</param>
        public static ImmutableArray<RoamingNetworkChangeSetSignature> InChangeSetSignatureOrder(IReadOnlyList<RoamingNetworkChangeSetSignature> Signatures)

            => Signatures.Count == 0
                   ? []
                   : [ Signatures[0],
                       .. Signatures.Skip(1).OrderBy(signature => signature.KeyId, StringComparer.Ordinal) ];

        #endregion

        #region NamedChangeSetSignatures(Signature, out ChangeSetSignatures, out ErrorResponse)

        /// <summary>
        /// The signatures of the change set of this commit the given signature covers, in the order it covers them: those it
        /// names (commitSignature/v2), every one in the order this commit holds them otherwise (commitSignature/v1). A
        /// signature naming one this commit does not hold can not be checked here.
        /// </summary>
        /// <param name="Signature">A signature of this commit.</param>
        /// <param name="ChangeSetSignatures">The signatures of the change set it covers.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public Boolean NamedChangeSetSignatures(RoamingNetworkCommitSignature                                       Signature,
                                                out ImmutableArray<RoamingNetworkChangeSetSignature>                ChangeSetSignatures,
                                                [NotNullWhen(false)] out String?                                    ErrorResponse)
        {

            var held = ChangeSet?.Signatures ?? [];

            if (Signature.ChangeSetSignatures is not ImmutableArray<String> keyIds)
            {
                ChangeSetSignatures  = held;
                ErrorResponse        = null;
                return true;
            }

            if (!NamesChangeSetSignatures)
            {
                ChangeSetSignatures  = [];
                ErrorResponse        = ParentIds.IsEmpty
                                           ? "A signature of a genesis commit must not name the property 'changeSetSignatures'!"
                                           : "A signature of a merge commit must not name the property 'changeSetSignatures'!";
                return false;
            }

            var named = ImmutableArray.CreateBuilder<RoamingNetworkChangeSetSignature>(keyIds.Length);

            foreach (var keyId in keyIds)
            {

                if (held.FirstOrDefault(signature => signature.KeyId == keyId) is not RoamingNetworkChangeSetSignature changeSetSignature)
                {
                    ChangeSetSignatures  = [];
                    ErrorResponse        = $"The signature of the commit '{Id}' by '{Signature.KeyId}' covers a signature of its change set by '{keyId}', which the commit does not hold here!";
                    return false;
                }

                named.Add(changeSetSignature);

            }

            ChangeSetSignatures  = named.MoveToImmutable();
            ErrorResponse        = null;
            return true;

        }

        #endregion

        #region CoversEveryChangeSetSignature(Signature)

        /// <summary>
        /// Whether the given signature of this commit covers every signature of its change set it holds, in any order.
        /// </summary>
        /// <param name="Signature">A signature of this commit.</param>
        public Boolean CoversEveryChangeSetSignature(RoamingNetworkCommitSignature Signature)

            => Signature.ChangeSetSignatures is not ImmutableArray<String> keyIds ||
               keyIds.Length == (ChangeSet?.Signatures.Length ?? 0) &&
               (ChangeSet?.Signatures ?? []).All(signature => keyIds.Contains(signature.KeyId));

        #endregion


        #region WithSignatures(Signatures)

        /// <summary>
        /// Return this commit with the given signatures added, unless it has them already.
        /// The identification stays the same.
        /// </summary>
        /// <param name="Signatures">Signatures of this commit.</param>
        public RoamingNetworkCommit WithSignatures(IEnumerable<RoamingNetworkCommitSignature> Signatures)
        {

            var newSignatures = RoamingNetworkCommitSignature.NotYetIn(this.Signatures, Signatures);

            return newSignatures.Length == 0
                       ? this
                       : new RoamingNetworkCommit(ParentIds,
                                                  RoamingNetworkId,
                                                  Revision,
                                                  ETags,
                                                  ChangeSet,
                                                  Epoch,
                                                  IdentificationHash,
                                                  Profiles,
                                                  this.Signatures.AddRange(newSignatures));

        }

        #endregion

        #region CreateSignature(PrivateKey, KeyId, Algorithm, Role, Signer = null, SignedAt = null, Deterministic = true)

        /// <summary>
        /// Create a signature of this commit, e.g. to send it to the leading server; the commit stays unchanged.
        /// The signature of the commit of a change set names the signatures of the change set it covers, every one this
        /// commit holds, in their order (commitSignature/v2, NamesChangeSetSignatures), unless told to cover them unnamed
        /// (commitSignature/v1).
        /// Deterministic ECDSA uses RFC 6979; private keys are never retained.
        /// </summary>
        /// <param name="PrivateKey">The private key.</param>
        /// <param name="KeyId">The application identifier of the key.</param>
        /// <param name="Algorithm">The signature algorithm.</param>
        /// <param name="Role">The role of the signer, e.g. leader or roamingNetworkOperator.</param>
        /// <param name="Signer">The optional name of the signer.</param>
        /// <param name="SignedAt">When the commit is signed, now otherwise.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        /// <param name="NameChangeSetSignatures">Whether to name the signatures of the change set it covers, where there are any to name.</param>
        public RoamingNetworkCommitSignature CreateSignature(AsymmetricKeyParameter  PrivateKey,
                                                             String                  KeyId,
                                                             COSEAlgorithm           Algorithm,
                                                             String                  Role,
                                                             String?                 Signer                    = null,
                                                             DateTimeOffset?         SignedAt                  = null,
                                                             Boolean                 Deterministic             = true,
                                                             Boolean                 NameChangeSetSignatures   = true)
        {

            ArgumentNullException.ThrowIfNull(PrivateKey);

            if (!PrivateKey.IsPrivate)
                throw new ArgumentException("Signing requires a private asymmetric key.", nameof(PrivateKey));

            var named     = NameChangeSetSignatures && NamesChangeSetSignatures
                                ? ChangeSet!.Signatures.Select(signature => signature.KeyId)
                                : null;

            // Without a value yet, only to get the signed fields exactly as they will be written.
            var unsigned  = new RoamingNetworkCommitSignature(Role, Signer, SignedAt ?? Timestamp.Now, Algorithm.Name, KeyId, "-", named);
            var value     = Algorithm.Sign(GetSigningBytes(unsigned), PrivateKey, Deterministic: Deterministic);

            return new RoamingNetworkCommitSignature(unsigned.Role,
                                                     unsigned.Signer,
                                                     unsigned.SignedAt,
                                                     unsigned.Algorithm,
                                                     unsigned.KeyId,
                                                     Convert.ToBase64String(value),
                                                     unsigned.ChangeSetSignatures);

        }

        #endregion

        #region CreateSignature(PrivateKey, KeyId, Role, Signer = null, SignedAt = null, Algorithm = null, Deterministic = true)

        /// <summary>
        /// Create a signature of this commit with a Styx COSE key, honoring its algorithm restriction.
        /// </summary>
        /// <param name="PrivateKey">The private COSE key.</param>
        /// <param name="KeyId">The application identifier of the key.</param>
        /// <param name="Role">The role of the signer, e.g. leader or roamingNetworkOperator.</param>
        /// <param name="Signer">The optional name of the signer.</param>
        /// <param name="SignedAt">When the commit is signed, now otherwise.</param>
        /// <param name="Algorithm">The signature algorithm, the one of the key otherwise.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        /// <param name="NameChangeSetSignatures">Whether to name the signatures of the change set it covers, where there are any to name.</param>
        public RoamingNetworkCommitSignature CreateSignature(COSEKey          PrivateKey,
                                                             String           KeyId,
                                                             String           Role,
                                                             String?          Signer                    = null,
                                                             DateTimeOffset?  SignedAt                  = null,
                                                             COSEAlgorithm?   Algorithm                 = null,
                                                             Boolean          Deterministic             = true,
                                                             Boolean          NameChangeSetSignatures   = true)
        {

            ArgumentNullException.ThrowIfNull(PrivateKey);

            var selected = Algorithm ?? PrivateKey.Algorithm ??
                           throw new ArgumentException("An explicit algorithm or a key algorithm is required.", nameof(Algorithm));

            if (PrivateKey.Algorithm is { } restricted && restricted != selected)
                throw new ArgumentException("The selected algorithm differs from the key's algorithm restriction.", nameof(Algorithm));

            return CreateSignature(PrivateKey.ToPrivateKey(), KeyId, selected, Role, Signer, SignedAt, Deterministic, NameChangeSetSignatures);

        }

        #endregion

        #region Sign           (PrivateKey, KeyId, Algorithm, Role, Signer = null, SignedAt = null, Deterministic = true)

        /// <summary>
        /// Return this commit with a new signature added. The identification stays the same.
        /// </summary>
        /// <param name="PrivateKey">The private key.</param>
        /// <param name="KeyId">The application identifier of the key.</param>
        /// <param name="Algorithm">The signature algorithm.</param>
        /// <param name="Role">The role of the signer, e.g. leader or roamingNetworkOperator.</param>
        /// <param name="Signer">The optional name of the signer.</param>
        /// <param name="SignedAt">When the commit is signed, now otherwise.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        /// <param name="NameChangeSetSignatures">Whether to name the signatures of the change set it covers, where there are any to name.</param>
        public RoamingNetworkCommit Sign(AsymmetricKeyParameter  PrivateKey,
                                         String                  KeyId,
                                         COSEAlgorithm           Algorithm,
                                         String                  Role,
                                         String?                 Signer                    = null,
                                         DateTimeOffset?         SignedAt                  = null,
                                         Boolean                 Deterministic             = true,
                                         Boolean                 NameChangeSetSignatures   = true)

            => WithSignatures([ CreateSignature(PrivateKey, KeyId, Algorithm, Role, Signer, SignedAt, Deterministic, NameChangeSetSignatures) ]);

        #endregion


        #region VerifySignature(Signature, PublicKey, ExpectedKeyId, out ErrorResponse)

        /// <summary>
        /// Verify the given signature of this commit with a trusted public key and its expected key identification.
        /// Unknown profiles, noncanonical Base64, mismatched keys and malformed inputs return false.
        /// </summary>
        /// <param name="Signature">A signature of this commit.</param>
        /// <param name="PublicKey">The trusted public key.</param>
        /// <param name="ExpectedKeyId">The key identification of the trusted public key.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public Boolean VerifySignature(RoamingNetworkCommitSignature     Signature,
                                       AsymmetricKeyParameter            PublicKey,
                                       String                            ExpectedKeyId,
                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            ErrorResponse = null;

            try
            {

                ArgumentNullException.ThrowIfNull(Signature);
                ArgumentNullException.ThrowIfNull(PublicKey);

                if (PublicKey.IsPrivate)
                    throw new ArgumentException("Verification requires a public asymmetric key.", nameof(PublicKey));


                if (Signature.KeyId != ExpectedKeyId)
                    throw new ArgumentException("The signature key ID does not match the trusted key ID.");

                if (!COSEAlgorithm.TryParse(Signature.Algorithm, out var algorithm) || algorithm.Name != Signature.Algorithm)
                    throw new ArgumentException("Unknown or noncanonical signature algorithm.");

                var value = Convert.FromBase64String(Signature.Value);

                if (value.Length == 0 || Convert.ToBase64String(value) != Signature.Value)
                    throw new ArgumentException("Signature Value must contain nonempty canonical standard Base64.");

                return algorithm.Verify(GetSigningBytes(Signature), value, PublicKey, out ErrorResponse);

            }
            catch (Exception exception)
            {
                ErrorResponse = exception.Message;
                return false;
            }

        }

        #endregion

        #region VerifySignature(Signature, PublicKey, ExpectedKeyId, out ErrorResponse)

        /// <summary>
        /// Verify the given signature of this commit with a trusted Styx COSE public key, honoring its algorithm restriction.
        /// </summary>
        /// <param name="Signature">A signature of this commit.</param>
        /// <param name="PublicKey">The trusted public COSE key.</param>
        /// <param name="ExpectedKeyId">The key identification of the trusted public key.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public Boolean VerifySignature(RoamingNetworkCommitSignature     Signature,
                                       COSEKey                           PublicKey,
                                       String                            ExpectedKeyId,
                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            ErrorResponse = null;

            try
            {

                ArgumentNullException.ThrowIfNull(Signature);
                ArgumentNullException.ThrowIfNull(PublicKey);

                if (PublicKey.IsPrivate)
                    throw new ArgumentException("Supply the public COSE key for verification.", nameof(PublicKey));

                if (PublicKey.Algorithm is { } restricted && Signature.Algorithm != restricted.Name)
                    throw new ArgumentException("The signature algorithm differs from the key's algorithm restriction.");

                return VerifySignature(Signature, PublicKey.ToPublicKey(), ExpectedKeyId, out ErrorResponse);

            }
            catch (Exception exception)
            {
                ErrorResponse = exception.Message;
                return false;
            }

        }

        #endregion


        #region GetSigningBytes(Signature)

        /// <summary>
        /// The signature input of the given signature of this commit, as Styx canonical JSON: the JSON-LD context of a
        /// commit signature, the signed fields of the signature and the JSON representation of this commit with its own
        /// context and the signatures of its change set, but without the signatures of this commit. A signature naming the
        /// signatures of the change set it covers (commitSignature/v2) signs the commit with exactly those, in the order it
        /// names them, and the names as well (SPECIFICATION.md, section 5.4).
        /// </summary>
        /// <param name="Signature">A signature of this commit; its value is not part of the input.</param>
        public Byte[] GetSigningBytes(RoamingNetworkCommitSignature Signature)
        {

            if (!COSEAlgorithm.TryParse(Signature.Algorithm, out var algorithm) || !algorithm.IsSupportedForSigning)
                throw new ArgumentException("The algorithm is not supported for asymmetric signing.", nameof(Signature));

            if (!NamedChangeSetSignatures(Signature, out var covered, out var coveredError))
                throw new ArgumentException(coveredError, nameof(Signature));

            var json = new JObject(
                           new JProperty(RoamingNetworkCommitSignature.PropertyKeys.Context,    Signature.Context),
                           new JProperty(RoamingNetworkCommitSignature.PropertyKeys.Algorithm,  Signature.Algorithm),
                           new JProperty(RoamingNetworkCommitSignature.PropertyKeys.KeyId,      Signature.KeyId),
                           new JProperty(RoamingNetworkCommitSignature.PropertyKeys.Role,       Signature.Role),
                           new JProperty(RoamingNetworkCommitSignature.PropertyKeys.SignedAt,   Signature.SignedAt.ToISO8601())
                       );

            if (Signature.Signer is not null)
                json.Add(RoamingNetworkCommitSignature.PropertyKeys.Signer, Signature.Signer);

            if (Signature.ChangeSetSignatures is ImmutableArray<String> keyIds)
                json.Add(RoamingNetworkCommitSignature.PropertyKeys.ChangeSetSignatures, new JArray(keyIds));

            var commit = ToJSON(Embedded: false, IncludeSignatures: false);

            // The commit with the signatures of its change set the signature covers, as the change set writes them.
            if (Signature.ChangeSetSignatures is not null && ChangeSet is not null)
                commit[PropertyKeys.ChangeSet] = ChangeSet.WithSignatures(covered).ToJSON(Embedded: true, IncludeSignatures: true);

            json.Add(PropertyKeys.Commit, commit);

            return CanonicalJSON.ToUTF8Bytes(json);

        }

        #endregion

    }

}

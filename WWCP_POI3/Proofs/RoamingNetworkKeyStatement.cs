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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.Pkcs;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// One signature of a key statement: by one identity key of the roaming network operator.
    /// </summary>
    /// <param name="Algorithm">The COSE name of the signature algorithm, e.g. ES512.</param>
    /// <param name="KeyId">The @id of the identity key that signed it.</param>
    /// <param name="Value">The signature value, canonical Base64.</param>
    public sealed record RoamingNetworkKeyStatementSignature(String  Algorithm,
                                                             String  KeyId,
                                                             String  Value)
    {

        /// <summary>
        /// Its JSON representation: {algorithm, keyId, value}.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty(RoamingNetworkKeyStatement.PropertyKeys.Algorithm,  Algorithm),
                    new JProperty(RoamingNetworkKeyStatement.PropertyKeys.KeyId,      KeyId),
                    new JProperty(RoamingNetworkKeyStatement.PropertyKeys.Value,      Value));

    }


    /// <summary>
    /// A key statement of a roaming network operator (SPECIFICATION.md, section 8.6): its identity keys and its
    /// minConsensus, signed with identity keys of as many holders. An app that pins identity keys of the operator, e.g. by
    /// scanning the QR code of a RoamingNetworkTrustAnchor, trusts the identity keys it names, and through them the
    /// signing keys they certify (RoamingNetworkSigningKeyCertificate), without trusting the network that names them. It
    /// changes only with the identity keys or the quorum, not with the signing keys, which each holder certifies on its
    /// own. It is part of the content: the roaming network operator embeds it as keyStatement, so that every proof of a
    /// charging station gives it, peers take it and witnesses see it.
    /// </summary>
    /// <remarks>
    /// It names the minConsensus of the operator and is signed by identity keys of as many holders, each signature in its
    /// signatures, so that the holders of a quorum sign it together (SPECIFICATION.md, section 4.1): each signs the same
    /// input with its own algorithm and keyId, and adds its signature to those of the others (WithSignature(…)). An
    /// operator without a quorum is one holder with a minConsensus of one, and signs it alone.
    /// </remarks>
    public sealed class RoamingNetworkKeyStatement
    {

        #region Data

        /// <summary>
        /// The name of the property of the roaming network operator embedding it.
        /// </summary>
        public const String JSONProperty    = "keyStatement";

        /// <summary>
        /// The JSON-LD context of the object, which names what its signatures sign and in which version: naming the
        /// minConsensus of the operator, signed by identity keys of as many holders. It is part of their signature input
        /// also where it is embedded, as in the roaming network operator.
        /// </summary>
        public const String JSONLDContext   = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/keyStatement/v3";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of its JSON-LD context, written unless it is embedded.
            /// </summary>
            public const String  Context                   = "@context";

            /// <summary>
            /// The property of the identification of its roaming network.
            /// </summary>
            public const String  RoamingNetworkId          = "roamingNetworkId";

            /// <summary>
            /// The property of the identification of the roaming network operator stating it.
            /// </summary>
            public const String  RoamingNetworkOperatorId  = "roamingNetworkOperatorId";

            /// <summary>
            /// The property of the identity keys of the roaming network operator.
            /// </summary>
            public const String  IdentityKeys              = POIPartyKeys.IdentityKeysProperty;

            /// <summary>
            /// The property of how many holders of the keys of the operator of one kind sign.
            /// </summary>
            public const String  MinConsensus              = POIPartyKeys.MinConsensusProperty;

            /// <summary>
            /// The property of its signing timestamp.
            /// </summary>
            public const String  SignedAt                  = "signedAt";

            /// <summary>
            /// The property of the end of its validity.
            /// </summary>
            public const String  ValidUntil                = "validUntil";

            /// <summary>
            /// The property of its signatures.
            /// </summary>
            public const String  Signatures                = "signatures";

            /// <summary>
            /// The property of the algorithm of a signature.
            /// </summary>
            public const String  Algorithm                 = "algorithm";

            /// <summary>
            /// The property of the identification of the identity key of a signature.
            /// </summary>
            public const String  KeyId                     = "keyId";

            /// <summary>
            /// The property of the value of a signature.
            /// </summary>
            public const String  Value                     = "value";

        }

        #endregion


        /// <summary>
        /// The roaming network.
        /// </summary>
        public RoamingNetwork_Id                                    RoamingNetworkId            { get; }

        /// <summary>
        /// The roaming network operator stating it.
        /// </summary>
        public RoamingNetworkOperator_Id                            RoamingNetworkOperatorId    { get; }

        /// <summary>
        /// The identity keys of the roaming network operator, with their holders: they certify its signing keys and sign
        /// its next key statements, so a verifier trusting this statement may trust them as well, e.g. when the operator
        /// replaces an identity key.
        /// </summary>
        public ImmutableArray<POIPublicKey>                         IdentityKeys                { get; }

        /// <summary>
        /// The @ids of its identity keys per holder, as it names their holders, the keys naming none having one holder
        /// together: what a trust anchor of this statement pins, and what a verifier trusting it knows of the holders of
        /// the keys of a later statement (SPECIFICATION.md, section 8.6).
        /// </summary>
        public IEnumerable<IEnumerable<String>>                     Holders

            => IdentityKeys.GroupBy(identityKey => identityKey.HolderOrUnnamed, StringComparer.Ordinal).
                            Select (holder      => holder.Select(identityKey => identityKey.Id));

        /// <summary>
        /// How many holders of the identity keys sign it, and of the signing keys they certify attest a version: the
        /// minConsensus of the roaming network operator (SPECIFICATION.md, section 4.1).
        /// </summary>
        public Byte                                                 MinConsensus                { get; }

        /// <summary>
        /// When it was signed, signed as text: yyyy-MM-ddTHH:mm:ss.fffZ.
        /// </summary>
        public DateTimeOffset                                       SignedAt                    { get; }

        /// <summary>
        /// Until when it is valid: a verifier refuses it afterwards.
        /// </summary>
        public DateTimeOffset                                       ValidUntil                  { get; }

        /// <summary>
        /// Its signatures, each by another identity key.
        /// </summary>
        public ImmutableArray<RoamingNetworkKeyStatementSignature>  Signatures                  { get; }

        /// <summary>
        /// The SHA-256 of the canonical JSON of its content without signatures, as 64 lowercase hexadecimal digits
        /// (GetContentBytes(); SPECIFICATION.md, sections 4.2 and 8.6).
        /// </summary>
        public String                                               ContentDigest
            => Convert.ToHexStringLower(SHA256.HashData(GetContentBytes()));

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a key statement of its parts, naming the minConsensus of the operator, signed by identity keys of as many
        /// holders; Create(…) signs a new one.
        /// </summary>
        public RoamingNetworkKeyStatement(RoamingNetwork_Id                                 RoamingNetworkId,
                                          RoamingNetworkOperator_Id                         RoamingNetworkOperatorId,
                                          IEnumerable<POIPublicKey>                         IdentityKeys,
                                          Byte                                              MinConsensus,
                                          DateTimeOffset                                    SignedAt,
                                          DateTimeOffset                                    ValidUntil,
                                          IEnumerable<RoamingNetworkKeyStatementSignature>  Signatures)
        {

            this.IdentityKeys  = POIPublicKey.Ordered(IdentityKeys, "identity key of a key statement");
            this.Signatures    = [ .. Signatures ?? [] ];

            if (this.IdentityKeys.IsEmpty)
                throw new ArgumentException("A key statement names at least one identity key.", nameof(IdentityKeys));

            if (this.IdentityKeys.FirstOrDefault(key => !key.Usages.IsEmpty) is POIPublicKey withUsages)
                throw new ArgumentException($"The identity key '{withUsages.Id}' of a key statement names no usages: they are of signing keys!", nameof(IdentityKeys));

            if (ValidUntil < SignedAt)
                throw new ArgumentException("A key statement is not valid until before it was signed.", nameof(ValidUntil));

            if (MinConsensus < 1)
                throw new ArgumentException("The minConsensus of a key statement is at least one.", nameof(MinConsensus));

            if (this.Signatures.IsEmpty ||
                this.Signatures.Any(signature => signature is null                               ||
                                                 String.IsNullOrWhiteSpace(signature.Algorithm)  ||
                                                 String.IsNullOrWhiteSpace(signature.KeyId)      ||
                                                 String.IsNullOrEmpty     (signature.Value)))
            {
                throw new ArgumentException("A key statement requires an algorithm, a key identification and a value of every signature.", nameof(Signatures));
            }

            if (this.Signatures.Select(signature => signature.KeyId).Distinct(StringComparer.Ordinal).Count() != this.Signatures.Length)
                throw new ArgumentException("An identity key signs a key statement once.", nameof(Signatures));

            this.RoamingNetworkId          = RoamingNetworkId;
            this.RoamingNetworkOperatorId  = RoamingNetworkOperatorId;
            this.MinConsensus              = MinConsensus;
            this.SignedAt                  = SignedAt;
            this.ValidUntil                = ValidUntil;

        }

        #endregion


        #region (static) Create(IdentityKey,      Algorithm,    MinConsensus, RoamingNetworkId, RoamingNetworkOperatorId, IdentityKeys, SignedAt, ValidUntil, Deterministic = true)

        /// <summary>
        /// Sign a new key statement with the given private identity key of a roaming network operator: with a minConsensus
        /// of one without a quorum, or as the first holder of its quorum, the others adding their signatures with
        /// WithSignature(…).
        /// </summary>
        /// <param name="IdentityKey">The private identity key.</param>
        /// <param name="Algorithm">The signature algorithm.</param>
        /// <param name="MinConsensus">The minConsensus of the roaming network operator.</param>    
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="IdentityKeys">The identity keys of the operator, which certify its signing keys and sign its next key statements.</param>
        /// <param name="SignedAt">When it is signed.</param>
        /// <param name="ValidUntil">Until when it is valid.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public static RoamingNetworkKeyStatement Create(AsymmetricKeyParameter      IdentityKey,
                                                        COSEAlgorithm               Algorithm,
                                                        Byte                        MinConsensus,
                                                        RoamingNetwork_Id           RoamingNetworkId,
                                                        RoamingNetworkOperator_Id   RoamingNetworkOperatorId,
                                                        IEnumerable<POIPublicKey>   IdentityKeys,
                                                        DateTimeOffset              SignedAt,
                                                        DateTimeOffset              ValidUntil,
                                                        Boolean                     Deterministic   = true)
        {

            ArgumentNullException.ThrowIfNull(IdentityKey);

            return Create([ (IdentityKey, Algorithm) ],
                          MinConsensus,
                          RoamingNetworkId,
                          RoamingNetworkOperatorId,
                          IdentityKeys,
                          SignedAt,
                          ValidUntil,
                          Deterministic);

        }

        #endregion

        #region (static) Create(SigningCOSEPair,                MinConsensus, RoamingNetworkId, RoamingNetworkOperatorId, IdentityKeys, SignedAt, ValidUntil, Deterministic = true)

        /// <summary>
        /// Sign a new key statement with the given private identity key of a roaming network operator: with a minConsensus
        /// of one without a quorum, or as the first holder of its quorum, the others adding their signatures with
        /// WithSignature(…).
        /// </summary>
        /// <param name="SigningCOSEPair">The COSE pair of the private identity key and its signature algorithm.</param>
        /// <param name="MinConsensus">The minConsensus of the roaming network operator.</param>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="IdentityKeys">The identity keys of the operator, which certify its signing keys and sign its next key statements.</param>
        /// <param name="SignedAt">When it is signed.</param>
        /// <param name="ValidUntil">Until when it is valid.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public static RoamingNetworkKeyStatement Create(COSEKeyPair                 SigningCOSEPair,
                                                        Byte                        MinConsensus,
                                                        RoamingNetwork_Id           RoamingNetworkId,
                                                        RoamingNetworkOperator_Id   RoamingNetworkOperatorId,
                                                        IEnumerable<POIPublicKey>   IdentityKeys,
                                                        DateTimeOffset              SignedAt,
                                                        DateTimeOffset              ValidUntil,
                                                        Boolean                     Deterministic   = true)

            => Create([ SigningCOSEPair ],
                      MinConsensus,
                      RoamingNetworkId,
                      RoamingNetworkOperatorId,
                      IdentityKeys,
                      SignedAt,
                      ValidUntil,
                      Deterministic);

        #endregion

        #region (static) Create(IdentityKeys,     MinConsensus, RoamingNetworkId, RoamingNetworkOperatorId, IdentityKeys, SignedAt, ValidUntil, Deterministic = true)

        /// <summary>
        /// Sign a new key statement with the given private identity keys of the roaming network operator, e.g. of the
        /// holders of its quorum signing it at one place. Holders signing it each at their own place add their signatures
        /// with WithSignature(…).
        /// </summary>
        /// <param name="SigningIdentityKeys">The private identity keys signing it, each with its signature algorithm.</param>
        /// <param name="MinConsensus">The minConsensus of the roaming network operator.</param>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="IdentityKeys">The identity keys of the operator, which certify its signing keys and sign its next key statements.</param>
        /// <param name="SignedAt">When it is signed.</param>
        /// <param name="ValidUntil">Until when it is valid.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public static RoamingNetworkKeyStatement Create(IEnumerable<(AsymmetricKeyParameter Key, COSEAlgorithm Algorithm)>  SigningIdentityKeys,
                                                        Byte                                                                MinConsensus,
                                                        RoamingNetwork_Id                                                   RoamingNetworkId,
                                                        RoamingNetworkOperator_Id                                           RoamingNetworkOperatorId,
                                                        IEnumerable<POIPublicKey>                                           IdentityKeys,
                                                        DateTimeOffset                                                      SignedAt,
                                                        DateTimeOffset                                                      ValidUntil,
                                                        Boolean                                                             Deterministic   = true)
        {

            var signingIdentityKeys = SigningIdentityKeys?.ToArray() ?? [];

            if (signingIdentityKeys.Length == 0)
                throw new ArgumentException("A key statement is signed by at least one identity key.", nameof(SigningIdentityKeys));

            // The first signature, then the others: each signs the same input with its own algorithm and keyId.
            var statement = new RoamingNetworkKeyStatement(
                                RoamingNetworkId,
                                RoamingNetworkOperatorId,
                                IdentityKeys,
                                MinConsensus,
                                Truncated(SignedAt),
                                Truncated(ValidUntil),
                                [ new RoamingNetworkKeyStatementSignature("-", "-", "-") ]
                            );

            statement = statement.Signed(signingIdentityKeys[0].Key, signingIdentityKeys[0].Algorithm, Deterministic, Replace: true);

            foreach (var (key, algorithm) in signingIdentityKeys.Skip(1))
                statement = statement.WithSignature(key, algorithm, Deterministic);

            return statement;

        }

        #endregion

        #region (static) Create(SigningCOSEPairs, MinConsensus, RoamingNetworkId, RoamingNetworkOperatorId, IdentityKeys, SignedAt, ValidUntil, Deterministic = true)

        /// <summary>
        /// Sign a new key statement with the given private identity keys of the roaming network operator, e.g. of the
        /// holders of its quorum signing it at one place. Holders signing it each at their own place add their signatures
        /// with WithSignature(…).
        /// </summary>
        /// <param name="SigningCOSEPairs">The private identity keys signing it, each with its signature algorithm.</param>
        /// <param name="MinConsensus">The minConsensus of the roaming network operator.</param>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="IdentityKeys">The identity keys of the operator, which certify its signing keys and sign its next key statements.</param>
        /// <param name="SignedAt">When it is signed.</param>
        /// <param name="ValidUntil">Until when it is valid.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public static RoamingNetworkKeyStatement Create(IEnumerable<COSEKeyPair>    SigningCOSEPairs,
                                                        Byte                        MinConsensus,
                                                        RoamingNetwork_Id           RoamingNetworkId,
                                                        RoamingNetworkOperator_Id   RoamingNetworkOperatorId,
                                                        IEnumerable<POIPublicKey>   IdentityKeys,
                                                        DateTimeOffset              SignedAt,
                                                        DateTimeOffset              ValidUntil,
                                                        Boolean                     Deterministic   = true)
        {

            var signingCosePairs = SigningCOSEPairs?.ToArray() ?? [];

            if (signingCosePairs.Length == 0)
                throw new ArgumentException("A key statement is signed by at least one identity key.", nameof(SigningCOSEPairs));

            // The first signature, then the others: each signs the same input with its own algorithm and keyId.
            var statement = new RoamingNetworkKeyStatement(
                                RoamingNetworkId,
                                RoamingNetworkOperatorId,
                                IdentityKeys,
                                MinConsensus,
                                Truncated(SignedAt),
                                Truncated(ValidUntil),
                                [ new RoamingNetworkKeyStatementSignature("-", "-", "-") ]
                            );

            statement = statement.Signed(signingCosePairs[0].Private, signingCosePairs[0].Algorithm, Deterministic, Replace: true);

            foreach (var signingCOSEPair in signingCosePairs.Skip(1))
                statement = statement.WithSignature(signingCOSEPair, Deterministic);

            return statement;

        }

        #endregion


        #region WithSignature(IdentityKey, Algorithm, Deterministic = true)

        /// <summary>
        /// This key statement with the signature of one more identity key, e.g. of another holder of the quorum of the
        /// roaming network operator: the same input, signed with its own algorithm and keyId.
        /// </summary>
        /// <param name="IdentityKey">The private identity key.</param>
        /// <param name="Algorithm">The signature algorithm.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public RoamingNetworkKeyStatement WithSignature(AsymmetricKeyParameter  IdentityKey,
                                                        COSEAlgorithm           Algorithm,
                                                        Boolean                 Deterministic   = true)

            => Signed(
                   IdentityKey,
                   Algorithm,
                   Deterministic,
                   Replace: false
               );

        #endregion

        #region WithSignature(CosePair,               Deterministic = true)

        /// <summary>
        /// This key statement with the signature of one more identity key, e.g. of another holder of the quorum of the
        /// roaming network operator: the same input, signed with its own algorithm and keyId.
        /// </summary>
        /// <param name="CosePair">The COSE pair of the private identity key and its signature algorithm.</param>
        /// <param name="Deterministic">Whether to sign deterministically.</param>
        public RoamingNetworkKeyStatement WithSignature(COSEKeyPair  CosePair,
                                                        Boolean      Deterministic   = true)

            => Signed(
                   CosePair.Private,
                   CosePair.Algorithm,
                   Deterministic,
                   Replace: false
               );

        #endregion


        #region WithSignatures(Signatures)

        /// <summary>
        /// This key statement with the given signatures in place of its own, e.g. the union of the signatures gathered
        /// across servers (SPECIFICATION.md, section 4.2).
        /// </summary>
        /// <param name="Signatures">Its signatures.</param>
        public RoamingNetworkKeyStatement WithSignatures(IEnumerable<RoamingNetworkKeyStatementSignature> Signatures)

            => new (RoamingNetworkId,
                    RoamingNetworkOperatorId,
                    IdentityKeys,
                    MinConsensus,
                    SignedAt,
                    ValidUntil,
                    Signatures);

        #endregion


        #region (private) Signed(IdentityKey, Algorithm, Deterministic, Replace)

        /// <summary>
        /// This key statement with the signature of the given identity key, in place of its signatures or in addition to
        /// them.
        /// </summary>
        private RoamingNetworkKeyStatement Signed(AsymmetricKeyParameter  IdentityKey,
                                                  COSEAlgorithm           Algorithm,
                                                  Boolean                 Deterministic,
                                                  Boolean                 Replace)
        {

            ArgumentNullException.ThrowIfNull(IdentityKey);

            if (!IdentityKey.IsPrivate)
                throw new ArgumentException("Signing requires a private asymmetric key.", nameof(IdentityKey));

            var keyId = POIPublicKey.From(IdentityKey).Id;

            if (!Replace && Signatures.Any(signature => signature.KeyId == keyId))
                throw new ArgumentException($"The identity key '{keyId}' signed the key statement already!", nameof(IdentityKey));

            var signature = new RoamingNetworkKeyStatementSignature(
                                Algorithm.Name,
                                keyId,
                                Convert.ToBase64String(Algorithm.Sign(GetSigningBytes(Algorithm.Name, keyId), IdentityKey, Deterministic: Deterministic))
                            );

            return new RoamingNetworkKeyStatement(RoamingNetworkId,
                                                  RoamingNetworkOperatorId,
                                                  IdentityKeys,
                                                  MinConsensus,
                                                  SignedAt,
                                                  ValidUntil,
                                                  Replace ? [ signature ] : [ .. Signatures, signature ]);

        }

        #endregion

        #region IsValidAt(Timestamp = null)

        /// <summary>
        /// Whether it is valid at the given time: not before it was signed, not after its validUntil.
        /// </summary>
        public Boolean IsValidAt(DateTimeOffset? Timestamp = null)
        {

            var timestamp = Timestamp ?? org.GraphDefined.Vanaheimr.Illias.Timestamp.Now;

            return SignedAt  <= timestamp &&
                   timestamp <= ValidUntil;

        }

        #endregion

        #region VerifySignature(IdentityKey, out ErrorResponse)

        /// <summary>
        /// Verify the signature of this key statement by the given public identity key, whose @id one of its signatures
        /// names. Unknown profiles, noncanonical Base64, other keys and malformed inputs return false.
        /// </summary>
        /// <param name="IdentityKey">The public identity key.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public Boolean VerifySignature(POIPublicKey                      IdentityKey,
                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (Signatures.FirstOrDefault(signature => signature.KeyId == IdentityKey.Id) is not RoamingNetworkKeyStatementSignature signature)
            {
                ErrorResponse = "The key statement is signed by another key.";
                return false;
            }

            return VerifySignature(signature, IdentityKey, out ErrorResponse);

        }

        #endregion

        #region (private) VerifySignature(Signature, IdentityKey, out ErrorResponse)

        private Boolean VerifySignature(RoamingNetworkKeyStatementSignature  Signature,
                                        POIPublicKey                         IdentityKey,
                                        [NotNullWhen(false)] out String?     ErrorResponse)
        {

            ErrorResponse = null;

            try
            {

                if (Signature.KeyId != IdentityKey.Id)
                    throw new ArgumentException("The key statement is signed by another key.");

                if (!COSEAlgorithm.TryParse(Signature.Algorithm, out var algorithm) || algorithm.Name != Signature.Algorithm)
                    throw new ArgumentException("Unknown or noncanonical signature algorithm.");

                if (IdentityKey.Key.Algorithm is { } restricted && restricted.Name != Signature.Algorithm)
                    throw new ArgumentException("The signature algorithm differs from the key's algorithm restriction.");

                var value = Convert.FromBase64String(Signature.Value);

                if (value.Length == 0 || Convert.ToBase64String(value) != Signature.Value)
                    throw new ArgumentException("The value must contain nonempty canonical standard Base64.");

                return algorithm.Verify(GetSigningBytes(Signature.Algorithm, Signature.KeyId), value, IdentityKey.Key.ToPublicKey(), out ErrorResponse);

            }
            catch (Exception exception)
            {
                ErrorResponse = exception.Message;
                return false;
            }

        }

        #endregion

        #region TryVerify(TrustedIdentityKeyIds, OtherIdentityKeys, out ErrorResponse, MinConsensus = 1, At = null)

        /// <summary>
        /// Verify this key statement against identity keys the verifier trusts by their @ids, each of a holder of its own:
        /// as TryVerify(TrustedHolders, …) does. A verifier knowing that one holder holds several of them, e.g. by a trust
        /// anchor, names them per holder there.
        /// </summary>
        /// <param name="TrustedIdentityKeyIds">The @ids of the identity keys the verifier trusts, each of a holder of its own.</param>
        /// <param name="OtherIdentityKeys">Other identity keys, whose @ids the verifier may trust.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="MinConsensus">How many holders of trusted identity keys must have signed it at least, e.g. as a trust anchor names it.</param>
        /// <param name="At">An optional time it must be valid at, e.g. now.</param>
        public Boolean TryVerify(IEnumerable<String>                 TrustedIdentityKeyIds,
                                 IEnumerable<POIPublicKey>?          OtherIdentityKeys,
                                 [NotNullWhen(false)] out String?    ErrorResponse,
                                 Byte                                MinConsensus   = 1,
                                 DateTimeOffset?                     At             = null)

            => TryVerify(TrustedIdentityKeyIds.Select(id => (IEnumerable<String>) [ id ]),
                         OtherIdentityKeys,
                         out _,
                         out ErrorResponse,
                         MinConsensus,
                         At);

        #endregion

        #region TryVerify(TrustedHolders, OtherIdentityKeys, out HolderOf, out ErrorResponse, MinConsensus = 1, At = null)

        /// <summary>
        /// Verify this key statement against identity keys the verifier trusts by their @ids, per holder, e.g. those of a
        /// trust anchor it scanned: it must be signed by trusted identity keys of as many holders as the given minConsensus
        /// and its own require, the keys given among its own identity keys or among the given other ones, e.g. those of the
        /// roaming network operator a proof gives, each found by its @id, the SHA-256 thumbprint of the key, and valid when
        /// it was signed. Every signature must be valid; those of keys not trusted are not counted. The holders are counted
        /// as the verifier knows them, never as this statement names them, and this statement must name the trusted keys it
        /// names as the verifier knows their holders: one holder for the keys of one, another for those of every other
        /// (SPECIFICATION.md, section 8.6). So no holder counts twice by naming a key of its own as another's. With a time
        /// given, it must also be valid then (IsValidAt); without, only its signatures are verified, e.g. as part of the
        /// content.
        /// </summary>
        /// <param name="TrustedHolders">The @ids of the identity keys the verifier trusts, per holder.</param>
        /// <param name="OtherIdentityKeys">Other identity keys, whose @ids the verifier may trust.</param>
        /// <param name="HolderOf">The holder of every identity key the verifier trusts then, by its @id: those of this statement, and the trusted ones, as this statement names their holders or, where it names none of a holder, as the verifier knows it.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="MinConsensus">How many holders of trusted identity keys must have signed it at least, e.g. as a trust anchor names it.</param>
        /// <param name="At">An optional time it must be valid at, e.g. now.</param>
        public Boolean TryVerify(IEnumerable<IEnumerable<String>>                                  TrustedHolders,
                                 IEnumerable<POIPublicKey>?                                        OtherIdentityKeys,
                                 [NotNullWhen(true)]  out IReadOnlyDictionary<String, String>?     HolderOf,
                                 [NotNullWhen(false)] out String?                                  ErrorResponse,
                                 Byte                                                              MinConsensus   = 1,
                                 DateTimeOffset?                                                   At             = null)

            => TryVerifyRequiring(TrustedHolders,
                                  OtherIdentityKeys,
                                  out HolderOf,
                                  out ErrorResponse,
                                  Math.Max(MinConsensus, this.MinConsensus),
                                  At);


        /// <summary>
        /// Verify this key statement against the given trusted identity keys, per holder, signed by trusted ones of as
        /// many holders as required: the given minConsensus and its own, or, as the successor of a statement trusted
        /// (TryVerifyChain), the quorum of that one alone.
        /// </summary>
        private Boolean TryVerifyRequiring(IEnumerable<IEnumerable<String>>                                  TrustedHolders,
                                           IEnumerable<POIPublicKey>?                                        OtherIdentityKeys,
                                           [NotNullWhen(true)]  out IReadOnlyDictionary<String, String>?     HolderOf,
                                           [NotNullWhen(false)] out String?                                  ErrorResponse,
                                           Int32                                                             Required,
                                           DateTimeOffset?                                                   At)
        {

            HolderOf = null;

            var trustedHolders  = TrustedHolders.Select(keys => keys.ToArray()).ToArray();
            var trusted         = new Dictionary<String, Int32>(StringComparer.Ordinal);

            for (var holder = 0; holder < trustedHolders.Length; holder++)
                foreach (var id in trustedHolders[holder])
                    if (!trusted.TryAdd(id, holder))
                    {
                        ErrorResponse = $"The identity key '{id}' is trusted as one of two holders!";
                        return false;
                    }

            // This statement names the trusted keys as the verifier knows their holders.
            var nameOf    = new Dictionary<Int32, String>();
            var holderOf  = new Dictionary<String, Int32>(StringComparer.Ordinal);

            foreach (var identityKey in IdentityKeys)
            {

                if (!trusted.TryGetValue(identityKey.Id, out var holder))
                    continue;

                var name = identityKey.HolderOrUnnamed;

                if ((nameOf.  TryGetValue(holder, out var named) && named != name) ||
                    (holderOf.TryGetValue(name,   out var other) && other != holder))
                {
                    ErrorResponse = $"The key statement names the holder of the trusted identity key '{identityKey.Id}' otherwise than it is trusted!";
                    return false;
                }

                nameOf  [holder] = name;
                holderOf[name]   = holder;

            }

            var keys      = IdentityKeys.Concat(OtherIdentityKeys ?? []).ToArray();
            var required  = Required;
            var holders   = new HashSet<Int32>();

            if (Signatures.Length == 1 && required == 1 && !trusted.ContainsKey(Signatures[0].KeyId))
            {
                ErrorResponse = $"The key statement is signed by the key '{Signatures[0].KeyId}', which is not trusted!";
                return false;
            }

            foreach (var signature in Signatures)
            {

                // By a key neither the statement names nor the verifier was given, e.g. one of the statement before that
                // left with this one: passed over, as it can not be verified here and counts for nothing. Where the
                // statements are followed one after the other, the one before gives it (TryVerifyChain).
                if (keys.FirstOrDefault(key => key.Id == signature.KeyId) is not POIPublicKey identityKey)
                    continue;

                if (!identityKey.IsValidAt(SignedAt))
                {
                    ErrorResponse = $"The identity key '{signature.KeyId}' was not valid when the key statement was signed!";
                    return false;
                }

                if (!VerifySignature(signature, identityKey, out ErrorResponse))
                    return false;

                if (trusted.TryGetValue(signature.KeyId, out var holder))
                    holders.Add(holder);

            }

            if (holders.Count < required)
            {
                ErrorResponse = $"The key statement is signed by trusted identity keys of {holders.Count} holder{(holders.Count == 1 ? "" : "s")}, not of {required}!";
                return false;
            }

            if (At is DateTimeOffset at && !IsValidAt(at))
            {
                ErrorResponse = $"The key statement is not valid at {at.ToISO8601()}: it was signed at {SignedAt.ToISO8601()} and is valid until {ValidUntil.ToISO8601()}!";
                return false;
            }

            // Trusted then: its own identity keys, as it names their holders, and the trusted ones it does not name, as it
            // names the holder of another key of theirs, or else as a holder of its own the verifier knows.
            var result = IdentityKeys.ToDictionary(identityKey => identityKey.Id, identityKey => identityKey.HolderOrUnnamed, StringComparer.Ordinal);

            for (var holder = 0; holder < trustedHolders.Length; holder++)
                foreach (var id in trustedHolders[holder])
                    result.TryAdd(id, nameOf.TryGetValue(holder, out var name) ? name : $"\0{trustedHolders[holder][0]}");

            HolderOf       = result;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region (static) TryVerifyChain(KeyStatements, TrustedHolders, out Verified, out HolderOf, out ErrorResponse, MinConsensus = 1, At = null, OtherIdentityKeys = null)

        /// <summary>
        /// Verify the given key statements of one roaming network operator, the oldest first, as a server gives them
        /// (GET ~/RNs/{RN_Id}/keyStatements), against identity keys the verifier trusts by their @ids, per holder, e.g.
        /// those of a trust anchor it scanned some time ago: the succession from what it trusts to the last of them
        /// (SPECIFICATION.md, section 8.6). The statements before the first one verified as a single one is
        /// (TryVerify), e.g. those older than the trust anchor, are passed over. Every statement after it must follow
        /// the one before:
        ///  - of the same roaming network and operator, signed not before it and while it was valid;
        ///  - signed by identity keys the one before names, of as many of its holders as its minConsensus requires:
        ///    the quorum before decides who holds the keys after it, as it signs the change set stating them
        ///    (section 4.1), so a second holder joins the only one, and one of three leaves;
        ///  - and signed by its own identity keys of as many holders as its own minConsensus requires, as every key
        ///    statement of a version is.
        /// The last one must be valid at the given time. A chain not leading from the trusted keys to its last
        /// statement is refused: nothing of it is trusted then.
        /// </summary>
        /// <param name="KeyStatements">The key statements, the oldest first.</param>
        /// <param name="TrustedHolders">The @ids of the identity keys the verifier trusts, per holder.</param>
        /// <param name="Verified">The last key statement: the one of the head of the server that gave them.</param>
        /// <param name="HolderOf">The holder of every identity key of the last key statement, by its @id.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="MinConsensus">How many holders of trusted identity keys must have signed the first statement verified at least, e.g. as a trust anchor names it.</param>
        /// <param name="At">An optional time the last statement must be valid at, e.g. now.</param>
        /// <param name="OtherIdentityKeys">Other identity keys, whose @ids the verifier may trust, e.g. those of the roaming network operator.</param>
        public static Boolean TryVerifyChain(IEnumerable<RoamingNetworkKeyStatement>                   KeyStatements,
                                             IEnumerable<IEnumerable<String>>                          TrustedHolders,
                                             [NotNullWhen(true)]  out RoamingNetworkKeyStatement?      Verified,
                                             [NotNullWhen(true)]  out IReadOnlyDictionary<String, String>?  HolderOf,
                                             [NotNullWhen(false)] out String?                          ErrorResponse,
                                             Byte                                                      MinConsensus        = 1,
                                             DateTimeOffset?                                           At                  = null,
                                             IEnumerable<POIPublicKey>?                                OtherIdentityKeys   = null)
        {

            Verified  = null;
            HolderOf  = null;

            var statements  = KeyStatements.ToArray();
            var others      = OtherIdentityKeys?.ToArray() ?? [];

            RoamingNetworkKeyStatement?           before    = null;
            IReadOnlyDictionary<String, String>?  holderOf  = null;
            String?                               firstError = null;

            for (var index = 0; index < statements.Length; index++)
            {

                var statement  = statements[index];
                var last       = index == statements.Length - 1;

                // A statement but the last was replaced by the one after it: valid then, whatever became of it since.
                var at         = last ? At : statements[index + 1].SignedAt;

                if (before is null)
                {

                    // Not yet on trusted ground: as a single statement is verified, or passed over.
                    if (statement.TryVerify(TrustedHolders, others, out holderOf, out var error, MinConsensus, at))
                        before = statement;

                    else
                        firstError ??= error;

                    continue;

                }

                if (statement.RoamingNetworkId         != before.RoamingNetworkId ||
                    statement.RoamingNetworkOperatorId != before.RoamingNetworkOperatorId)
                {
                    ErrorResponse = $"The key statement {index + 1} of {statements.Length} is one of the roaming network operator '{statement.RoamingNetworkOperatorId}' of '{statement.RoamingNetworkId}', not of '{before.RoamingNetworkOperatorId}' of '{before.RoamingNetworkId}'!";
                    return false;
                }

                // Not signed before the one it follows: that one was verified as valid at the signedAt of this one (at),
                // and IsValidAt refuses any time before its own signedAt.

                // By the quorum before, among the keys the statement before names, as it names their holders ...
                if (!statement.TryVerifyRequiring(before.Holders,
                                                  [ .. before.IdentityKeys, .. others ],
                                                  out _,
                                                  out var successionError,
                                                  before.MinConsensus,
                                                  at))
                {
                    ErrorResponse = $"The key statement {index + 1} of {statements.Length} does not follow the one before: {successionError}";
                    return false;
                }

                // ... and by its own quorum, among its own keys.
                if (!statement.TryVerifyRequiring(statement.Holders,
                                                  [ .. before.IdentityKeys, .. others ],
                                                  out holderOf,
                                                  out var ownError,
                                                  statement.MinConsensus,
                                                  at))
                {
                    ErrorResponse = $"The key statement {index + 1} of {statements.Length} is not signed by its own quorum: {ownError}";
                    return false;
                }

                before = statement;

            }

            if (before is null || holderOf is null)
            {
                ErrorResponse = statements.Length == 0
                                    ? "No key statement is given!"
                                    : $"None of the {statements.Length} key statements is signed by the trusted identity keys: {firstError}";
                return false;
            }

            // The last of them: once one is verified, each after it is, or the chain is refused.
            Verified       = before;
            HolderOf       = before.IdentityKeys.ToDictionary(identityKey => identityKey.Id, identityKey => identityKey.HolderOrUnnamed, StringComparer.Ordinal);
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region GetContentBytes()

        /// <summary>
        /// What this key statement states, as Styx canonical JSON: its JSON-LD context, its roaming network and operator, the
        /// identity keys and the minConsensus of the operator, when it was signed and until when it is valid; no signatures.
        /// The same embedded or not and whoever signed it, so that a verifier binds a decision to it
        /// (RoamingNetworkTrustContext).
        /// </summary>
        public Byte[] GetContentBytes()
        {

            var json = Content();

            json.AddFirst(new JProperty(PropertyKeys.Context, JSONLDContext));

            return CanonicalJSON.ToUTF8Bytes(json);

        }

        #endregion

        #region GetSigningBytes()

        /// <summary>
        /// The signature input of the first signature of this key statement, as Styx canonical JSON: its signed fields,
        /// without its value.
        /// </summary>
        public Byte[] GetSigningBytes()

            => GetSigningBytes(Signatures[0].Algorithm, Signatures[0].KeyId);

        #endregion

        #region GetSigningBytes(Algorithm, KeyId)

        /// <summary>
        /// The signature input of a signature of this key statement with the given algorithm and identity key, as Styx
        /// canonical JSON: its JSON-LD context, what it states, the algorithm and the keyId; no signature.
        /// </summary>
        /// <param name="Algorithm">The COSE name of the signature algorithm.</param>
        /// <param name="KeyId">The @id of the identity key.</param>
        public Byte[] GetSigningBytes(String  Algorithm,
                                      String  KeyId)
        {

            var json = Content();

            json.AddFirst(new JProperty(PropertyKeys.Context, JSONLDContext));
            json.Add(PropertyKeys.Algorithm,  Algorithm);
            json.Add(PropertyKeys.KeyId,      KeyId);

            return CanonicalJSON.ToUTF8Bytes(json);

        }

        #endregion

        private static String SerializeToBase64(AsymmetricKeyParameter key)
        {

            byte[] der;

            if (key.IsPrivate)
            {
                // PKCS#8 PrivateKeyInfo
                var privateKeyInfo = PrivateKeyInfoFactory.CreatePrivateKeyInfo(key);
                der = privateKeyInfo.GetDerEncoded();
            }
            else
            {
                // X.509 SubjectPublicKeyInfo
                var publicKeyInfo = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key);
                der = publicKeyInfo.GetDerEncoded();
            }

            return Convert.ToBase64String(der);

        }



        #region (static) TryParse(Text, out KeyStatement, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON text of a key statement, read as POIJSON.Read() reads it. Dates stay text, so signed
        /// values keep their exact representation. Its signatures are not verified here.
        /// </summary>
        public static Boolean TryParse(String                                                Text,
                                       [NotNullWhen(true)]  out RoamingNetworkKeyStatement?  KeyStatement,
                                       [NotNullWhen(false)] out String?                      ErrorResponse)
        {

            KeyStatement = null;

            try
            {

                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "The given JSON text must be a JSON object!";
                    return false;
                }

                return TryParse(json, out KeyStatement, out ErrorResponse);

            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }

        }

        #endregion

        #region (static) TryParse(JSON, out KeyStatement, out ErrorResponse)

        /// <summary>
        /// What a key statement names.
        /// </summary>
        private static readonly String[] StatementProperties = [ PropertyKeys.Context,
                                                                 PropertyKeys.RoamingNetworkId,
                                                                 PropertyKeys.RoamingNetworkOperatorId,
                                                                 PropertyKeys.IdentityKeys,
                                                                 PropertyKeys.MinConsensus,
                                                                 PropertyKeys.SignedAt,
                                                                 PropertyKeys.ValidUntil,
                                                                 PropertyKeys.Signatures ];

        /// <summary>
        /// Try to parse the given JSON representation of a key statement, read with strings as strings: with its
        /// minConsensus and its signatures. Its signatures are not verified here. It is read as strictly as the content of a
        /// roaming network (SPECIFICATION.md, section 8.6): refused are a property it does not know, also of a key or a
        /// signature, an identification that is no text or not trimmed, an identity key naming usages and identity keys
        /// out of their order.
        /// </summary>
        public static Boolean TryParse(JObject                                               JSON,
                                       [NotNullWhen(true)]  out RoamingNetworkKeyStatement?  KeyStatement,
                                       [NotNullWhen(false)] out String?                      ErrorResponse)
        {

            KeyStatement = null;

            try
            {

                if (JSON[PropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of the key statement must be '{JSONLDContext}'!";
                    return false;
                }

                if (!JSON.ParseMandatory(PropertyKeys.RoamingNetworkId,
                                         "roaming network identification",
                                         RoamingNetwork_Id.TryParse,
                                         out RoamingNetwork_Id roamingNetworkId,
                                         out ErrorResponse) ||
                    !JSON.ParseMandatory(PropertyKeys.RoamingNetworkOperatorId,
                                         "roaming network operator identification",
                                         RoamingNetworkOperator_Id.TryParse,
                                         out RoamingNetworkOperator_Id roamingNetworkOperatorId,
                                         out ErrorResponse))
                {
                    return false;
                }

                // Signed is the text they are read as: of a number the text of it, of a text with white space around it the
                // trimmed one.
                if (Text(JSON, PropertyKeys.RoamingNetworkId) != roamingNetworkId.ToString())
                {
                    ErrorResponse = "Invalid 'roaming network identification'!";
                    return false;
                }

                if (Text(JSON, PropertyKeys.RoamingNetworkOperatorId) != roamingNetworkOperatorId.ToString())
                {
                    ErrorResponse = "Invalid 'roaming network operator identification'!";
                    return false;
                }

                if (!TryParseKeys(JSON, PropertyKeys.IdentityKeys, out var identityKeys, out ErrorResponse))
                    return false;

                if (identityKeys.Count == 0)
                {
                    ErrorResponse = $"A key statement requires its {PropertyKeys.IdentityKeys}!";
                    return false;
                }

                if (!TryParseTimestamp(JSON, PropertyKeys.SignedAt,   out var signedAt) ||
                    !TryParseTimestamp(JSON, PropertyKeys.ValidUntil, out var validUntil))
                {
                    ErrorResponse = $"The {PropertyKeys.SignedAt} and {PropertyKeys.ValidUntil} of a key statement must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                    return false;
                }

                if (JSON[PropertyKeys.MinConsensus] is not JToken minConsensusJSON  ||
                    minConsensusJSON.Type != JTokenType.Integer                     ||
                    minConsensusJSON.Value<Int64>() is < 1 or > Byte.MaxValue)
                {
                    ErrorResponse = $"A key statement requires its {PropertyKeys.MinConsensus}, a whole number from 1 to {Byte.MaxValue}!";
                    return false;
                }

                if (JSON[PropertyKeys.Signatures] is not JArray signaturesJSON || signaturesJSON.Count == 0)
                {
                    ErrorResponse = $"A key statement requires its {PropertyKeys.Signatures}!";
                    return false;
                }

                var signatures = new List<RoamingNetworkKeyStatementSignature>();

                foreach (var signatureJSON in signaturesJSON)
                {

                    if (signatureJSON is not JObject signatureObject                                                       ||
                        Text(signatureObject, PropertyKeys.Algorithm) is not String signatureAlgorithm || signatureAlgorithm.Length == 0 ||
                        Text(signatureObject, PropertyKeys.KeyId)     is not String signatureKeyId     || signatureKeyId.    Length == 0 ||
                        Text(signatureObject, PropertyKeys.Value)     is not String signatureValue     || signatureValue.    Length == 0)
                    {
                        ErrorResponse = "Every signature of a key statement requires an algorithm, a key identification and a value!";
                        return false;
                    }

                    if (signatureObject.Properties().FirstOrDefault(property => property.Name is not PropertyKeys.Algorithm
                                                                                             and not PropertyKeys.KeyId
                                                                                             and not PropertyKeys.Value) is JProperty unreadOfSignature)
                    {
                        ErrorResponse = $"A signature of a key statement must not name the property '{unreadOfSignature.Name}'!";
                        return false;
                    }

                    signatures.Add(new RoamingNetworkKeyStatementSignature(signatureAlgorithm, signatureKeyId, signatureValue));

                }

                if (JSON.Properties().FirstOrDefault(property => !StatementProperties.Contains(property.Name)) is JProperty unread)
                {
                    ErrorResponse = $"A key statement must not name the property '{unread.Name}'!";
                    return false;
                }

                var keyStatement = new RoamingNetworkKeyStatement(roamingNetworkId,
                                                                  roamingNetworkOperatorId,
                                                                  identityKeys,
                                                                  (Byte) minConsensusJSON.Value<Int64>(),
                                                                  signedAt,
                                                                  validUntil,
                                                                  signatures);

                // It orders its identity keys, and would be verified as if they were given so.
                if (!identityKeys.Select(key => key.Id).SequenceEqual(keyStatement.IdentityKeys.Select(key => key.Id), StringComparer.Ordinal))
                {
                    ErrorResponse = "The identity keys of a key statement are written in the order of their @ids!";
                    return false;
                }

                KeyStatement   = keyStatement;
                ErrorResponse  = null;
                return true;

            }
            catch (Exception e)
            {
                KeyStatement   = null;
                ErrorResponse  = "Invalid key statement: " + e.Message;
                return false;
            }

        }

        #endregion

        #region ToJSON(Embedded = false, CustomKeyStatementSerializer = null)

        /// <summary>
        /// Return the JSON representation of this key statement: what it states and its signatures.
        /// </summary>
        /// <param name="Embedded">Whether this data structure is embedded into another data structure.</param>
        /// <param name="CustomKeyStatementSerializer">An optional custom serializer of key statements.</param>
        public JObject ToJSON(Boolean                                                       Embedded                       = false,
                              CustomJObjectSerializerDelegate<RoamingNetworkKeyStatement>?  CustomKeyStatementSerializer   = null)
        {

            var json = Content();

            if (!Embedded)
                json.AddFirst(new JProperty(PropertyKeys.Context, JSONLDContext));

            json.Add(PropertyKeys.Signatures,      new JArray(Signatures.Select(signature => signature.ToJSON())));

            return CustomKeyStatementSerializer is not null
                       ? CustomKeyStatementSerializer(this, json)
                       : json;

        }

        #endregion


        #region (private) Content()

        /// <summary>
        /// What this key statement states, without its signatures: the identity keys and the minConsensus of the operator.
        /// </summary>
        private JObject Content()
        {

            var json = new JObject(
                           new JProperty(PropertyKeys.RoamingNetworkId,          RoamingNetworkId.        ToString()),
                           new JProperty(PropertyKeys.RoamingNetworkOperatorId,  RoamingNetworkOperatorId.ToString()),
                           new JProperty(PropertyKeys.IdentityKeys,              new JArray(IdentityKeys.Select(identityKey => identityKey.ToJSON(Embedded: true))))
                       );

            json.Add(PropertyKeys.MinConsensus,      MinConsensus);
            json.Add(PropertyKeys.SignedAt,          SignedAt.  ToISO8601());
            json.Add(PropertyKeys.ValidUntil,        ValidUntil.ToISO8601());

            return json;

        }

        #endregion

        #region (private static) TryParseKeys(JSON, PropertyName, out Keys, out ErrorResponse)

        private static Boolean TryParseKeys(JObject                           JSON,
                                            String                            PropertyName,
                                            out List<POIPublicKey>            Keys,
                                            [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Keys = [];

            if (JSON[PropertyName] is null)
            {
                ErrorResponse = null;
                return true;
            }

            if (JSON[PropertyName] is not JArray keysJSON)
            {
                ErrorResponse = $"The {PropertyName} of a key statement must be a JSON array!";
                return false;
            }

            foreach (var keyJSON in keysJSON)
            {

                // Usages are of signing keys (SPECIFICATION.md, section 4.1).
                if (keyJSON is not JObject keyObject || !POIPartyKeys.TryParseKey(keyObject, out var key, out _) || !key.Usages.IsEmpty)
                {
                    ErrorResponse = $"Invalid key in the {PropertyName} of a key statement!";
                    return false;
                }

                Keys.Add(key);

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) Truncated(Timestamp)

        /// <summary>
        /// The given timestamp to the millisecond, as it is signed.
        /// </summary>
        private static DateTimeOffset Truncated(DateTimeOffset Timestamp)

            => DateTimeOffset.Parse(Timestamp.ToISO8601(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

        #endregion

        #region (private static) Text(JSON, PropertyName)

        private static String? Text(JObject JSON, String PropertyName)

            => JSON[PropertyName]?.Type == JTokenType.String
                   ? JSON[PropertyName]!.Value<String>()
                   : null;

        #endregion

        #region (private static) TryParseTimestamp(JSON, PropertyName, out Timestamp)

        /// <summary>
        /// A mandatory timestamp, written exactly as yyyy-MM-ddTHH:mm:ss.fffZ.
        /// </summary>
        private static Boolean TryParseTimestamp(JObject             JSON,
                                                 String              PropertyName,
                                                 out DateTimeOffset  Timestamp)
        {

            Timestamp = default;

            return Text(JSON, PropertyName) is String text &&
                   DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out Timestamp) &&
                   Timestamp.ToISO8601() == text;

        }

        #endregion


        #region (override) ToString()

        /// <summary>
        /// Return a text representation of this object.
        /// </summary>
        public override String ToString()

            => $"Key statement of {RoamingNetworkOperatorId} for {RoamingNetworkId}: {IdentityKeys.Length} identity keys, minConsensus {MinConsensus}, valid until {ValidUntil.ToISO8601()}, signed by {String.Join(", ", Signatures.Select(signature => $"'{signature.KeyId}'"))}";

        #endregion

    }

}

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
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Locally pinned trust anchor of a discovery-list curator (SPECIFICATION.md, section 13.4,
    /// trustListCuratorAnchor/v1): e.g. a National Access Point, metrology authority, consumer association or fleet
    /// operator whose quorum-signed <see cref="TrustList"/> bundles the verifier reviews before importing.
    /// </summary>
    public sealed partial class TrustListCuratorAnchor
    {

        #region Data

        /// <summary>
        /// Optional JSON-LD context of a curator anchor.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/trustListCuratorAnchor/v1";

        [GeneratedRegex(@"^[0-9a-f]{64}\z")]
        internal static partial Regex LowerHex64();

        [GeneratedRegex(@"^[A-Z]{3}\z")]
        internal static partial Regex ISOAlpha3();

        [GeneratedRegex(@"^\d+(\.\d+){3}\z")]
        private static partial Regex IPv4Literal();

        private String? fingerprint;

        #endregion

        #region Properties

        /// <summary>
        /// Unique identifier of the curator.
        /// </summary>
        public String                                  IssuerId        { get; }

        /// <summary>
        /// Optional public HTTPS URLs serving this curator's signed discovery lists.
        /// </summary>
        public ImmutableArray<String>                  URLs            { get; }

        /// <summary>
        /// Identity-key @ids grouped per curator holder.
        /// </summary>
        public ImmutableArray<ImmutableArray<String>>  Holders         { get; }

        /// <summary>
        /// Minimum number of distinct curator holders required to sign a valid list.
        /// </summary>
        public Byte                                    MinConsensus    { get; }

        /// <summary>
        /// Optional localized display name of the curator.
        /// </summary>
        public JObject?                                Name            { get; }

        /// <summary>
        /// Canonical SHA-256 fingerprint of {holders, issuerId, minConsensus, urls} (SPECIFICATION.md, section 13.4).
        /// </summary>
        public String Fingerprint
            => fingerprint ??= ComputeFingerprint();

        #endregion

        #region Constructor(s)

        public TrustListCuratorAnchor(String                            IssuerId,
                                      IEnumerable<IEnumerable<String>>  Holders,
                                      Byte                              MinConsensus = 1,
                                      IEnumerable<String>?              URLs         = null,
                                      JObject?                          Name         = null)
        {

            if (!IsValidPublicationId(IssuerId, 512))
                throw new ArgumentException("Invalid curator issuerId!", nameof(IssuerId));

            var holderBuilder = ImmutableArray.CreateBuilder<ImmutableArray<String>>();
            var seenKeys      = new HashSet<String>(StringComparer.Ordinal);

            foreach (var group in Holders ?? [])
            {
                var keys = (group ?? []).ToImmutableArray();
                if (keys.Length is < 1 or > 8 || keys.Any(k => !LowerHex64().IsMatch(k ?? "")))
                    throw new ArgumentException("Invalid curator holders!", nameof(Holders));

                var localSeen = new HashSet<String>(StringComparer.Ordinal);
                foreach (var k in keys)
                {
                    if (!localSeen.Add(k) || !seenKeys.Add(k))
                        throw new ArgumentException("Invalid curator holders!", nameof(Holders));
                }

                holderBuilder.Add(keys);
            }

            if (holderBuilder.Count is < 1 or > 32)
                throw new ArgumentException("Invalid curator holders!", nameof(Holders));

            if (MinConsensus < 1 || MinConsensus > holderBuilder.Count)
                throw new ArgumentException("Invalid curator minConsensus!", nameof(MinConsensus));

            var urlList = (URLs ?? []).Select(NormalizePublicHTTPSURL).ToImmutableArray();
            if (urlList.Length > 8 || urlList.Any(u => u is null) || urlList.Distinct(StringComparer.Ordinal).Count() != urlList.Length)
                throw new ArgumentException("Invalid curator URLs!", nameof(URLs));

            if (Name is not null && !IsValidLocalizedObject(Name))
                throw new ArgumentException("Invalid localized name!", nameof(Name));

            this.IssuerId      = IssuerId;
            this.Holders       = holderBuilder.ToImmutable();
            this.MinConsensus  = MinConsensus;
            this.URLs          = [ .. urlList.Select(u => u!) ];
            this.Name          = Name is null ? null : (JObject) Name.DeepClone();

        }

        #endregion

        #region (static) TryParse(Text / JSON, out Anchor, out ErrorResponse)

        public static Boolean TryParse(String                                              Text,
                                       [NotNullWhen(true)]  out TrustListCuratorAnchor?    Anchor,
                                       [NotNullWhen(false)] out String?                    ErrorResponse)
        {
            Anchor = null;
            try
            {
                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "A curator anchor must be a JSON object!";
                    return false;
                }
                return TryParse(json, out Anchor, out ErrorResponse);
            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }
        }

        public static Boolean TryParse(JToken?                                             JSON,
                                       [NotNullWhen(true)]  out TrustListCuratorAnchor?    Anchor,
                                       [NotNullWhen(false)] out String?                    ErrorResponse)
        {

            Anchor = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "A curator anchor must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "A curator anchor", out ErrorResponse,
                                              "@context", "issuerId", "urls", "holders", "minConsensus", "name"))
            {
                return false;
            }

            if (json["@context"] is JToken ctx && (ctx.Type != JTokenType.String || ctx.Value<String>() != JSONLDContext))
            {
                ErrorResponse = $"The JSON-LD context of a curator anchor must be '{JSONLDContext}'!";
                return false;
            }

            if (json["issuerId"]?.Type != JTokenType.String ||
                !IsValidPublicationId(json["issuerId"]!.Value<String>(), 512))
            {
                ErrorResponse = "Invalid curator issuerId!";
                return false;
            }

            var issuerId = json["issuerId"]!.Value<String>()!;

            List<String>? urls = null;
            if (json["urls"] is JToken urlsToken)
            {
                if (urlsToken is not JArray urlsArr || urlsArr.Count is < 1 or > 8)
                {
                    ErrorResponse = "Invalid curator URLs!";
                    return false;
                }

                urls = [];
                foreach (var u in urlsArr)
                {
                    if (u.Type != JTokenType.String || NormalizePublicHTTPSURL(u.Value<String>()) is not String norm)
                    {
                        ErrorResponse = "Invalid curator URLs!";
                        return false;
                    }
                    urls.Add(norm);
                }

                if (urls.Distinct(StringComparer.Ordinal).Count() != urls.Count)
                {
                    ErrorResponse = "Invalid curator URLs!";
                    return false;
                }
            }

            if (json["holders"] is not JArray holdersArr || holdersArr.Count is < 1 or > 32)
            {
                ErrorResponse = "Invalid curator holders!";
                return false;
            }

            var holders  = new List<List<String>>();
            var seenKeys = new HashSet<String>(StringComparer.Ordinal);

            foreach (var entry in holdersArr)
            {
                List<String> group;
                if (entry.Type == JTokenType.String)
                {
                    group = [ entry.Value<String>()! ];
                }
                else if (entry is JArray arr && arr.Count is >= 1 and <= 8 && arr.All(x => x.Type == JTokenType.String))
                {
                    group = [ .. arr.Select(x => x.Value<String>()!) ];
                }
                else
                {
                    ErrorResponse = "Invalid curator holders!";
                    return false;
                }

                foreach (var keyId in group)
                {
                    if (!LowerHex64().IsMatch(keyId) || !seenKeys.Add(keyId))
                    {
                        ErrorResponse = "Invalid curator holders!";
                        return false;
                    }
                }

                holders.Add(group);
            }

            Byte minConsensus = 1;
            if (json["minConsensus"] is JToken mcToken)
            {
                if (mcToken.Type != JTokenType.Integer || mcToken.Value<Int64>() < 1 || mcToken.Value<Int64>() > holders.Count)
                {
                    ErrorResponse = "Invalid curator minConsensus!";
                    return false;
                }
                minConsensus = (Byte) mcToken.Value<Int64>();
            }

            JObject? name = null;
            if (json["name"] is JToken nameToken)
            {
                if (nameToken is not JObject nameObj || !IsValidLocalizedObject(nameObj))
                {
                    ErrorResponse = "Invalid localized name!";
                    return false;
                }
                name = (JObject) nameObj.DeepClone();
            }

            Anchor        = new TrustListCuratorAnchor(issuerId, holders, minConsensus, urls, name);
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region ToJSON(IncludeContext = true)

        public JObject ToJSON(Boolean IncludeContext = true)
        {
            var json = new JObject();
            if (IncludeContext)
                json["@context"] = JSONLDContext;
            json["issuerId"] = IssuerId;
            if (URLs.Length > 0)
                json["urls"] = new JArray(URLs);
            json["holders"] = new JArray(Holders.Select(h => new JArray(h)));
            if (MinConsensus > 1)
                json["minConsensus"] = MinConsensus;
            if (Name is not null)
                json["name"] = Name.DeepClone();
            return json;
        }

        private String ComputeFingerprint()
        {
            var normalizedUrls = URLs.Select(url => new Uri(url).AbsoluteUri.TrimEnd('/')).
                                      Order(StringComparer.Ordinal);

            var json = new JObject(
                           new JProperty("holders",       new JArray(Holders.Select(h => new JArray(h)))),
                           new JProperty("issuerId",      IssuerId),
                           new JProperty("minConsensus",  MinConsensus),
                           new JProperty("urls",          new JArray(normalizedUrls))
                       );

            return Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(json)));
        }

        #endregion

        #region Internal Validation Helpers

        internal static Boolean IsValidPublicationId(String? Text, Int32 MaxLength)
        {
            if (Text is null || Text.Length == 0 || Text.Length > MaxLength || Text.Trim() != Text)
                return false;
            foreach (var ch in Text)
                if (ch < 32)
                    return false;
            return true;
        }

        internal static Boolean IsValidLocalizedObject(JObject Obj)
        {
            if (Obj.Count == 0)
                return false;
            foreach (var prop in Obj.Properties())
            {
                if (String.IsNullOrWhiteSpace(prop.Name) || prop.Name.Trim() != prop.Name ||
                    prop.Value.Type != JTokenType.String ||
                    String.IsNullOrWhiteSpace(prop.Value.Value<String>()))
                {
                    return false;
                }
            }
            return true;
        }

        internal static String? NormalizePublicHTTPSURL(String? Text)
        {
            if (Text is null || Text.Length is 0 or > 2048 || Text.Trim() != Text)
                return null;

            if (!Uri.TryCreate(Text, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !String.IsNullOrEmpty(uri.UserInfo) ||
                !String.IsNullOrEmpty(uri.Fragment))
            {
                return null;
            }

            // "127.0.0.1." and "localhost." are the hosts without their dot at the end.
            var host = uri.IdnHost.ToLowerInvariant().Trim('[', ']').TrimEnd('.');
            if (host == "localhost"             ||
                host.EndsWith(".localhost", StringComparison.Ordinal) ||
                host.EndsWith(".local",     StringComparison.Ordinal) ||
                host == "::1"                   ||
                host.Contains(':')              ||
                IPv4Literal().IsMatch(host)     ||
                !host.Contains('.')             ||
                IPAddress.TryParse(host, out _))
            {
                return null;
            }

            return uri.AbsoluteUri;
        }

        #endregion

    }


    /// <summary>
    /// Embedded curator metadata inside a <see cref="TrustList"/> (SPECIFICATION.md, section 13.4).
    /// </summary>
    public sealed record TrustListIssuer(String                        Id,
                                         JObject?                      Name,
                                         String?                       URL,
                                         Byte                          MinConsensus,
                                         ImmutableArray<POIPublicKey>  IdentityKeys);

    /// <summary>
    /// One roaming-network trust-anchor entry in a <see cref="TrustList"/> (SPECIFICATION.md, section 13.4).
    /// </summary>
    public sealed record TrustListNetworkEntry(RoamingNetworkTrustAnchor  TrustAnchor,
                                               String?                    OperatorId,
                                               ImmutableArray<String>     Jurisdictions,
                                               JObject                    JSON)
    {
        public String PolicyId
            => TrustTransition.PolicyIdOf(TrustAnchor);
    }

    /// <summary>
    /// One independent checkpoint and/or price-publication witness entry in a <see cref="TrustList"/>
    /// (SPECIFICATION.md, section 13.4).
    /// </summary>
    public sealed record TrustListWitnessEntry(String                        Id,
                                               String                        Organization,
                                               JObject?                      Name,
                                               ImmutableArray<String>        Networks,
                                               ImmutableArray<POIPublicKey>  CheckpointKeys,
                                               ImmutableArray<POIPublicKey>  PublicationKeys,
                                               Int32?                        ClockErrorMs,
                                               DateTimeOffset                NotBefore,
                                               DateTimeOffset                NotAfter,
                                               String?                       JournalURL,
                                               ImmutableArray<String>        ReceiptEndpoints,
                                               JObject                       JSON)
    {
        public String Fingerprint
            => Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(JSON)));

        public ImmutableArray<String> AllKeyIds
            => [ .. CheckpointKeys.Select(k => k.Id).
                    Concat(PublicationKeys.Select(k => k.Id)).
                    Distinct(StringComparer.Ordinal).
                    Order(StringComparer.Ordinal) ];
    }

    /// <summary>
    /// One curator identity-key signature on a <see cref="TrustList"/>.
    /// </summary>
    public sealed record TrustListSignature(String  Algorithm,
                                            String  KeyId,
                                            String  Value);

    /// <summary>
    /// Previously verified <see cref="TrustList"/> state for strict monotonic sequence &amp; anti-rollback enforcement.
    /// </summary>
    public sealed record TrustListChainState(String          IssuerId,
                                             UInt64          Sequence,
                                             String          Digest,
                                             DateTimeOffset  SignedAt);


    /// <summary>
    /// A curator-signed roaming-network trust-anchor and witness discovery list
    /// (SPECIFICATION.md, section 13.4, trustList/v1).
    /// </summary>
    public sealed class TrustList
    {

        #region Data

        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/trustList/v1";
        public const Int32  MaxSize       = 2 * 1024 * 1024;
        public const UInt64 MaxSequence   = (1UL << 53) - 1;

        private String? digest;

        #endregion

        #region Properties

        public JObject                                 JSON            { get; }
        public TrustListIssuer                         Issuer          { get; }
        public UInt64                                  Sequence        { get; }
        public String?                                 Previous        { get; }
        public DateTimeOffset                          SignedAt        { get; }
        public DateTimeOffset                          ValidUntil      { get; }
        public ImmutableArray<TrustListNetworkEntry>   Networks        { get; }
        public ImmutableArray<TrustListWitnessEntry>   Witnesses       { get; }
        public ImmutableArray<TrustListSignature>      Signatures      { get; }

        /// <summary>
        /// SHA-256 of the canonical JSON of Content (with @context, without signatures), as 64 lowercase hex digits.
        /// </summary>
        public String Digest
            => digest ??= Convert.ToHexStringLower(SHA256.HashData(CanonicalJSON.ToUTF8Bytes(Content())));

        public TrustListChainState ChainState
            => new (Issuer.Id, Sequence, Digest, SignedAt);

        #endregion

        #region (private) Constructor

        private TrustList(JObject                                JSON,
                          TrustListIssuer                        Issuer,
                          UInt64                                 Sequence,
                          String?                                Previous,
                          DateTimeOffset                         SignedAt,
                          DateTimeOffset                         ValidUntil,
                          ImmutableArray<TrustListNetworkEntry>  Networks,
                          ImmutableArray<TrustListWitnessEntry>  Witnesses,
                          ImmutableArray<TrustListSignature>     Signatures)
        {
            this.JSON        = JSON;
            this.Issuer      = Issuer;
            this.Sequence    = Sequence;
            this.Previous    = Previous;
            this.SignedAt    = SignedAt;
            this.ValidUntil  = ValidUntil;
            this.Networks    = Networks;
            this.Witnesses   = Witnesses;
            this.Signatures  = Signatures;
        }

        #endregion

        #region Content() / GetSigningBytes(Algorithm, KeyId) / Sign(...)

        public JObject Content()
        {
            var copy = (JObject) JSON.DeepClone();
            copy.Remove("signatures");
            return copy;
        }

        public Byte[] GetSigningBytes(String Algorithm, String KeyId)
        {
            var sigObj = Content();
            sigObj["algorithm"] = Algorithm;
            sigObj["keyId"]     = KeyId;
            return CanonicalJSON.ToUTF8Bytes(sigObj);
        }

        public static JObject CreateSignature(JObject                 UnsignedOrSignedList,
                                              AsymmetricKeyParameter  PrivateKey,
                                              String                  KeyId,
                                              COSEAlgorithm           Algorithm,
                                              Boolean                 Deterministic = true)
        {
            var content = (JObject) UnsignedOrSignedList.DeepClone();
            content.Remove("signatures");
            content["@context"]  = JSONLDContext;

            var sigInput = (JObject) content.DeepClone();
            sigInput["algorithm"] = Algorithm.Name;
            sigInput["keyId"]     = KeyId;

            var sigBytes = Algorithm.Sign(CanonicalJSON.ToUTF8Bytes(sigInput), PrivateKey, Deterministic: Deterministic);

            return new JObject(
                       new JProperty("algorithm", Algorithm.Name),
                       new JProperty("keyId",     KeyId),
                       new JProperty("value",     Convert.ToBase64String(sigBytes))
                   );
        }

        #endregion

        #region (static) TryParse(Text / JSON, out TrustList, out ErrorResponse)

        public static Boolean TryParse(String                              Text,
                                       [NotNullWhen(true)]  out TrustList? List,
                                       [NotNullWhen(false)] out String?    ErrorResponse)
        {
            List = null;

            if (Text is null || Encoding.UTF8.GetByteCount(Text) > MaxSize)
            {
                ErrorResponse = "Trust list exceeds maximum size!";
                return false;
            }

            try
            {
                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "A trust list must be a JSON object!";
                    return false;
                }
                return TryParse(json, out List, out ErrorResponse, SizeChecked: true);
            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }
        }

        public static Boolean TryParse(JToken?                             JSON,
                                       [NotNullWhen(true)]  out TrustList? List,
                                       [NotNullWhen(false)] out String?    ErrorResponse)

            => TryParse(JSON, out List, out ErrorResponse, SizeChecked: false);

        private static Boolean TryParse(JToken?                             JSON,
                                        [NotNullWhen(true)]  out TrustList? List,
                                        [NotNullWhen(false)] out String?    ErrorResponse,
                                        Boolean                             SizeChecked)
        {

            List = null;

            if (JSON is not JObject json)
            {
                ErrorResponse = "A trust list must be a JSON object!";
                return false;
            }

            if (!SizeChecked && CanonicalJSON.ToUTF8Bytes(json).Length > MaxSize)
            {
                ErrorResponse = "Trust list exceeds maximum size!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(json, "A trust list", out ErrorResponse,
                                              "@context", "issuer", "sequence", "previous", "signedAt", "validUntil", "networks", "witnesses", "signatures"))
            {
                return false;
            }

            if (json["@context"]?.Type != JTokenType.String || json["@context"]!.Value<String>() != JSONLDContext)
            {
                ErrorResponse = $"The JSON-LD context of a trust list must be '{JSONLDContext}'!";
                return false;
            }

            // 1. Issuer
            if (json["issuer"] is not JObject issuerObj)
            {
                ErrorResponse = "A trust list requires an issuer object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(issuerObj, "A trust list issuer", out ErrorResponse,
                                              "id", "name", "url", "minConsensus", "identityKeys"))
            {
                return false;
            }

            if (issuerObj["id"]?.Type != JTokenType.String ||
                !TrustListCuratorAnchor.IsValidPublicationId(issuerObj["id"]!.Value<String>(), 512))
            {
                ErrorResponse = "Invalid trust list issuer id!";
                return false;
            }

            var issuerId = issuerObj["id"]!.Value<String>()!;

            JObject? issuerName = null;
            if (issuerObj["name"] is JToken issuerNameToken)
            {
                if (issuerNameToken is not JObject nameObj || !TrustListCuratorAnchor.IsValidLocalizedObject(nameObj))
                {
                    ErrorResponse = "Invalid localized name!";
                    return false;
                }
                issuerName = (JObject) nameObj.DeepClone();
            }

            String? issuerUrl = null;
            if (issuerObj["url"] is JToken urlToken)
            {
                if (urlToken.Type != JTokenType.String ||
                    TrustListCuratorAnchor.NormalizePublicHTTPSURL(urlToken.Value<String>()) is not String normUrl)
                {
                    ErrorResponse = "Public HTTPS URL required!";
                    return false;
                }
                issuerUrl = normUrl;
            }

            if (!TryParseEmbeddedKeyArray(issuerObj["identityKeys"], 32, out var identityKeys, out ErrorResponse))
                return false;

            if (identityKeys.Any(k => k.Usages.Any()))
            {
                ErrorResponse = "Curator identity keys must not declare usages!";
                return false;
            }

            var issuerHolderCount = identityKeys.Select(HolderGroupKey).Distinct(StringComparer.Ordinal).Count();
            Byte issuerMinConsensus = 1;
            if (issuerObj["minConsensus"] is JToken imcToken)
            {
                if (imcToken.Type != JTokenType.Integer ||
                    imcToken.Value<Int64>() < 1 ||
                    imcToken.Value<Int64>() > 32 ||
                    imcToken.Value<Int64>() > issuerHolderCount)
                {
                    ErrorResponse = "Invalid curator minConsensus!";
                    return false;
                }
                issuerMinConsensus = (Byte) imcToken.Value<Int64>();
            }

            var issuer = new TrustListIssuer(issuerId, issuerName, issuerUrl, issuerMinConsensus, identityKeys);

            // 2. Sequence & Previous
            if (json["sequence"] is not JValue { Type: JTokenType.Integer } seqVal ||
                seqVal.AsDecimal() < 0 ||
                seqVal.AsDecimal() > MaxSequence)
            {
                ErrorResponse = "Invalid trust list sequence!";
                return false;
            }

            var sequence = seqVal.Value<UInt64>();
            String? previous = null;
            if (json["previous"] is JToken prevToken)
            {
                if (prevToken.Type != JTokenType.String ||
                    prevToken.Value<String>() is not String prevStr ||
                    !TrustListCuratorAnchor.LowerHex64().IsMatch(prevStr))
                {
                    ErrorResponse = "Invalid trust list previous digest!";
                    return false;
                }
                previous = prevStr;
            }

            if ((sequence == 0) != (previous is null))
            {
                ErrorResponse = "Invalid trust list previous digest!";
                return false;
            }

            // 3. Timestamps
            if (!TryParseTimestamp(json, "signedAt",   out var signedAt,   out ErrorResponse) ||
                !TryParseTimestamp(json, "validUntil", out var validUntil, out ErrorResponse))
            {
                return false;
            }

            if (validUntil <= signedAt)
            {
                ErrorResponse = "Trust list validUntil must be strictly after signedAt!";
                return false;
            }

            // 4. Networks & Witnesses
            var hasNetworks  = json["networks"]  is not null;
            var hasWitnesses = json["witnesses"] is not null;

            if (!hasNetworks && !hasWitnesses)
            {
                ErrorResponse = "A trust list must contain at least one network or witness entry!";
                return false;
            }

            var networksBuilder   = ImmutableArray.CreateBuilder<TrustListNetworkEntry>();
            var rnoIdentityKeyIds = new HashSet<String>(StringComparer.Ordinal);

            if (hasNetworks)
            {
                if (json["networks"] is not JArray netArr || netArr.Count is < 1 or > 256)
                {
                    ErrorResponse = "Trust list networks must hold 1 to 256 entries!";
                    return false;
                }

                String? prevNetId = null;

                foreach (var entryToken in netArr)
                {
                    if (entryToken is not JObject entryObj)
                    {
                        ErrorResponse = "Each network entry in a trust list must be a JSON object!";
                        return false;
                    }

                    if (!HistoricalMeterEvidence.Only(entryObj, "A trust list network entry", out ErrorResponse,
                                                      "trustAnchor", "operatorId", "jurisdictions"))
                    {
                        return false;
                    }

                    if (entryObj["trustAnchor"] is not JObject anchorObj)
                    {
                        ErrorResponse = "Each network entry requires an embedded trustAnchor object!";
                        return false;
                    }

                    if (anchorObj["@context"] is not null)
                    {
                        ErrorResponse = "An embedded trust anchor must not carry '@context'!";
                        return false;
                    }

                    if (!RoamingNetworkTrustAnchor.TryParse(anchorObj, out var parsedAnchor, out ErrorResponse))
                        return false;

                    if (parsedAnchor.URLs.Any(u => TrustListCuratorAnchor.NormalizePublicHTTPSURL(u.ToString()) is null))
                    {
                        ErrorResponse = "Public HTTPS URL required!";
                        return false;
                    }

                    var canonicalAnchor = parsedAnchor.ToJSON();
                    canonicalAnchor.Remove("@context");

                    if (CanonicalJSON.Serialize(anchorObj) != CanonicalJSON.Serialize(canonicalAnchor))
                    {
                        ErrorResponse = "Embedded trust anchor is not in canonical written form!";
                        return false;
                    }

                    var currentNetId = parsedAnchor.Id.ToString();
                    if (prevNetId is not null && String.CompareOrdinal(prevNetId, currentNetId) >= 0)
                    {
                        ErrorResponse = "Trust list networks must be strictly ordered by @id without duplicates!";
                        return false;
                    }
                    prevNetId = currentNetId;

                    foreach (var holderKeys in parsedAnchor.Holders)
                        foreach (var kid in holderKeys)
                            rnoIdentityKeyIds.Add(kid);

                    String? operatorId = null;
                    if (entryObj["operatorId"] is JToken opToken)
                    {
                        if (opToken.Type != JTokenType.String ||
                            !TrustListCuratorAnchor.IsValidPublicationId(opToken.Value<String>(), 128))
                        {
                            ErrorResponse = "Invalid network operatorId!";
                            return false;
                        }
                        operatorId = opToken.Value<String>()!;
                    }

                    var jurisdictions = ImmutableArray<String>.Empty;
                    if (entryObj["jurisdictions"] is JToken jurToken)
                    {
                        if (jurToken is not JArray jurArr || jurArr.Count is < 1 or > 64)
                        {
                            ErrorResponse = "Jurisdictions must be strictly ordered 3-letter uppercase ISO codes!";
                            return false;
                        }

                        var jurBuilder = ImmutableArray.CreateBuilder<String>(jurArr.Count);
                        String? prevJur = null;
                        foreach (var jt in jurArr)
                        {
                            if (jt.Type != JTokenType.String ||
                                jt.Value<String>() is not String code ||
                                !TrustListCuratorAnchor.ISOAlpha3().IsMatch(code) ||
                                (prevJur is not null && String.CompareOrdinal(prevJur, code) >= 0))
                            {
                                ErrorResponse = "Jurisdictions must be strictly ordered 3-letter uppercase ISO codes!";
                                return false;
                            }
                            prevJur = code;
                            jurBuilder.Add(code);
                        }
                        jurisdictions = jurBuilder.ToImmutable();
                    }

                    networksBuilder.Add(new TrustListNetworkEntry(parsedAnchor, operatorId, jurisdictions, (JObject) entryObj.DeepClone()));
                }
            }

            var witnessesBuilder       = ImmutableArray.CreateBuilder<TrustListWitnessEntry>();
            var witnessKeyOrganization = new Dictionary<String, String>(StringComparer.Ordinal);

            if (hasWitnesses)
            {
                if (json["witnesses"] is not JArray witArr || witArr.Count is < 1 or > 256)
                {
                    ErrorResponse = "Trust list witnesses must hold 1 to 256 entries!";
                    return false;
                }

                String? prevWitId = null;

                foreach (var witToken in witArr)
                {
                    if (witToken is not JObject witObj)
                    {
                        ErrorResponse = "Each witness entry in a trust list must be a JSON object!";
                        return false;
                    }

                    if (!HistoricalMeterEvidence.Only(witObj, "A trust list witness entry", out ErrorResponse,
                                                      "id", "organization", "name", "networks", "checkpointKeys", "publicationKeys",
                                                      "clockErrorMs", "notBefore", "notAfter", "journalURL", "receiptEndpoints"))
                    {
                        return false;
                    }

                    if (witObj["id"]?.Type != JTokenType.String ||
                        witObj["organization"]?.Type != JTokenType.String ||
                        !TrustListCuratorAnchor.IsValidPublicationId(witObj["id"]!.Value<String>(), 512) ||
                        !TrustListCuratorAnchor.IsValidPublicationId(witObj["organization"]!.Value<String>(), 512))
                    {
                        ErrorResponse = "Invalid witness identifier or organization!";
                        return false;
                    }

                    var witId  = witObj["id"]!.          Value<String>()!;
                    var witOrg = witObj["organization"]!.Value<String>()!;

                    if (prevWitId is not null && String.CompareOrdinal(prevWitId, witId) >= 0)
                    {
                        ErrorResponse = "Trust list witnesses must be strictly ordered by id without duplicates!";
                        return false;
                    }
                    prevWitId = witId;

                    JObject? witName = null;
                    if (witObj["name"] is JToken wnToken)
                    {
                        if (wnToken is not JObject wnObj || !TrustListCuratorAnchor.IsValidLocalizedObject(wnObj))
                        {
                            ErrorResponse = "Invalid localized name!";
                            return false;
                        }
                        witName = (JObject) wnObj.DeepClone();
                    }

                    if (witObj["networks"] is not JArray witNetsArr || witNetsArr.Count is < 1 or > 64)
                    {
                        ErrorResponse = "Witness networks must be strictly ordered explicit network identifications!";
                        return false;
                    }

                    var witNetsBuilder = ImmutableArray.CreateBuilder<String>(witNetsArr.Count);
                    String? prevScope = null;
                    foreach (var scopeToken in witNetsArr)
                    {
                        if (scopeToken.Type != JTokenType.String ||
                            scopeToken.Value<String>() is not String scope ||
                            scope == "*" ||
                            !TrustListCuratorAnchor.IsValidPublicationId(scope, 128) ||
                            (prevScope is not null && String.CompareOrdinal(prevScope, scope) >= 0))
                        {
                            ErrorResponse = "Witness networks must be strictly ordered explicit network identifications!";
                            return false;
                        }
                        prevScope = scope;
                        witNetsBuilder.Add(scope);
                    }

                    var cpKeys  = ImmutableArray<POIPublicKey>.Empty;
                    var pubKeys = ImmutableArray<POIPublicKey>.Empty;

                    if (witObj["checkpointKeys"] is JToken cpToken)
                    {
                        if (!TryParseEmbeddedKeyArray(cpToken, 8, out cpKeys, out ErrorResponse))
                            return false;
                        if (cpKeys.Any(k => !k.MaySign(POIKeyUsages.Party)))
                        {
                            ErrorResponse = "Checkpoint witness key usage must allow 'party'!";
                            return false;
                        }
                    }

                    if (witObj["publicationKeys"] is JToken pubToken)
                    {
                        if (!TryParseEmbeddedKeyArray(pubToken, 8, out pubKeys, out ErrorResponse))
                            return false;
                        if (pubKeys.Any(k => !k.MaySign(POIKeyUsages.WitnessPublications)))
                        {
                            ErrorResponse = "Publication witness key usage must allow 'witnessPublications'!";
                            return false;
                        }
                    }

                    if (cpKeys.Length == 0 && pubKeys.Length == 0)
                    {
                        ErrorResponse = "A witness entry must declare checkpointKeys or publicationKeys!";
                        return false;
                    }

                    foreach (var k in cpKeys.Concat(pubKeys))
                    {
                        if (rnoIdentityKeyIds.Contains(k.Id))
                        {
                            ErrorResponse = "Witness key thumbprint conflicts with a roaming network operator identity key!";
                            return false;
                        }
                        if (witnessKeyOrganization.TryGetValue(k.Id, out var existingOrg) && existingOrg != witOrg)
                        {
                            ErrorResponse = "The same witness key cannot represent different organizations!";
                            return false;
                        }
                        witnessKeyOrganization[k.Id] = witOrg;
                    }

                    Int32? clockErrorMs = null;
                    if (witObj["clockErrorMs"] is JToken ceToken)
                    {
                        if (ceToken.Type != JTokenType.Integer || ceToken.Value<Int64>() is < 0 or > 300_000)
                        {
                            ErrorResponse = "Witness clockErrorMs must be an integer from 0 to 300000!";
                            return false;
                        }
                        clockErrorMs = (Int32) ceToken.Value<Int64>();
                    }
                    else if (pubKeys.Length > 0)
                    {
                        ErrorResponse = "Witness clockErrorMs is required when publicationKeys are declared!";
                        return false;
                    }

                    if (!TryParseTimestamp(witObj, "notBefore", out var notBefore, out ErrorResponse) ||
                        !TryParseTimestamp(witObj, "notAfter",  out var notAfter,  out ErrorResponse))
                    {
                        return false;
                    }

                    if (notAfter <= notBefore)
                    {
                        ErrorResponse = "Witness notAfter must be strictly after notBefore!";
                        return false;
                    }

                    String? journalURL = null;
                    if (witObj["journalURL"] is JToken jToken)
                    {
                        if (jToken.Type != JTokenType.String ||
                            TrustListCuratorAnchor.NormalizePublicHTTPSURL(jToken.Value<String>()) is not String normJ)
                        {
                            ErrorResponse = "Public HTTPS URL required!";
                            return false;
                        }
                        journalURL = normJ;
                    }

                    var receiptEndpoints = ImmutableArray<String>.Empty;
                    if (witObj["receiptEndpoints"] is JToken reToken)
                    {
                        if (reToken is not JArray reArr || reArr.Count is < 1 or > 4)
                        {
                            ErrorResponse = "Witness receiptEndpoints must hold 1 to 4 distinct public HTTPS URLs!";
                            return false;
                        }

                        var reBuilder = ImmutableArray.CreateBuilder<String>(reArr.Count);
                        var seenRe    = new HashSet<String>(StringComparer.Ordinal);
                        foreach (var epToken in reArr)
                        {
                            if (epToken.Type != JTokenType.String ||
                                TrustListCuratorAnchor.NormalizePublicHTTPSURL(epToken.Value<String>()) is not String normEp ||
                                !seenRe.Add(normEp))
                            {
                                ErrorResponse = "Witness receiptEndpoints must hold 1 to 4 distinct public HTTPS URLs!";
                                return false;
                            }
                            reBuilder.Add(normEp);
                        }
                        receiptEndpoints = reBuilder.ToImmutable();
                    }

                    witnessesBuilder.Add(new TrustListWitnessEntry(
                        witId, witOrg, witName, witNetsBuilder.ToImmutable(),
                        cpKeys, pubKeys, clockErrorMs, notBefore, notAfter,
                        journalURL, receiptEndpoints, (JObject) witObj.DeepClone()));
                }
            }

            // 5. Signatures
            if (json["signatures"] is not JArray sigsArr || sigsArr.Count is < 1 or > 32)
            {
                ErrorResponse = "A trust list requires 1 to 32 signatures!";
                return false;
            }

            var sigsBuilder = ImmutableArray.CreateBuilder<TrustListSignature>(sigsArr.Count);
            var seenSigKeys = new HashSet<String>(StringComparer.Ordinal);

            foreach (var sigToken in sigsArr)
            {
                if (sigToken is not JObject sigObj)
                {
                    ErrorResponse = "Each signature of a trust list must be a JSON object!";
                    return false;
                }

                if (!HistoricalMeterEvidence.Only(sigObj, "A trust list signature", out ErrorResponse,
                                                  "algorithm", "keyId", "value"))
                {
                    return false;
                }

                if (sigObj["algorithm"]?.Type != JTokenType.String ||
                    sigObj["keyId"]?.    Type != JTokenType.String ||
                    sigObj["value"]?.    Type != JTokenType.String)
                {
                    ErrorResponse = "Each signature of a trust list requires algorithm, keyId and value!";
                    return false;
                }

                var alg   = sigObj["algorithm"]!.Value<String>()!;
                var kid   = sigObj["keyId"]!.    Value<String>()!;
                var val   = sigObj["value"]!.    Value<String>()!;

                if (!TrustListCuratorAnchor.IsValidPublicationId(alg, 64) ||
                    !TrustListCuratorAnchor.LowerHex64().IsMatch(kid) ||
                    val.Length == 0)
                {
                    ErrorResponse = "Invalid signature fields on trust list!";
                    return false;
                }

                if (!seenSigKeys.Add(kid))
                {
                    ErrorResponse = "Duplicate signature keyId on trust list!";
                    return false;
                }

                sigsBuilder.Add(new TrustListSignature(alg, kid, val));
            }

            List = new TrustList(
                       (JObject) json.DeepClone(),
                       issuer,
                       sequence,
                       previous,
                       signedAt,
                       validUntil,
                       networksBuilder.ToImmutable(),
                       witnessesBuilder.ToImmutable(),
                       sigsBuilder.ToImmutable()
                   );

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryVerify(Curator, out Verified, out ErrorResponse, At, Previous = null)

        /// <summary>
        /// Verify this trust list against the given curator anchor at the given time, which signedAt ... validUntil must
        /// enclose, and after the given state of the list of the same curator accepted before, which an application holding
        /// one must give (SPECIFICATION.md 13.4).
        /// </summary>
        public Boolean TryVerify(TrustListCuratorAnchor                      Curator,
                                 [NotNullWhen(true)]  out VerifiedTrustList? Verified,
                                 [NotNullWhen(false)] out String?            ErrorResponse,
                                 DateTimeOffset                              At,
                                 TrustListChainState?                        Previous = null)
        {

            Verified = null;

            if (Curator is null)
            {
                ErrorResponse = "A curator anchor is required!";
                return false;
            }

            if (Issuer.Id != Curator.IssuerId)
            {
                ErrorResponse = $"Trust list issuer '{Issuer.Id}' does not match pinned curator '{Curator.IssuerId}'!";
                return false;
            }

            var trustedHolderOfKey = new Dictionary<String, Int32>(StringComparer.Ordinal);
            for (var idx = 0; idx < Curator.Holders.Length; idx++)
                foreach (var keyId in Curator.Holders[idx])
                    trustedHolderOfKey[keyId] = idx;

            var nameOfPinnedHolder = new Dictionary<Int32, String>( EqualityComparer<Int32>.Default);
            var pinnedHolderOfName = new Dictionary<String, Int32>(StringComparer.Ordinal);

            foreach (var key in Issuer.IdentityKeys)
            {
                if (!trustedHolderOfKey.TryGetValue(key.Id, out var holderIdx))
                    continue;

                var declaredName = HolderGroupKey(key);
                if ((nameOfPinnedHolder.TryGetValue(holderIdx, out var prevName) && prevName != declaredName) ||
                    (pinnedHolderOfName.TryGetValue(declaredName, out var prevIdx) && prevIdx != holderIdx))
                {
                    ErrorResponse = "Trust list re-groups pinned curator holders inconsistently!";
                    return false;
                }

                nameOfPinnedHolder[holderIdx]    = declaredName;
                pinnedHolderOfName[declaredName] = holderIdx;
            }

            var keysById            = Issuer.IdentityKeys.ToDictionary(k => k.Id, StringComparer.Ordinal);
            var signedHolderIndices = new HashSet<Int32>();

            foreach (var sig in Signatures)
            {
                if (!keysById.TryGetValue(sig.KeyId, out var key))
                    continue;

                if (!key.IsValidAt(SignedAt))
                {
                    ErrorResponse = $"Curator identity key '{key.Id}' was not valid at signedAt!";
                    return false;
                }

                if (!TryVerifySignature(sig.Algorithm, key, GetSigningBytes(sig.Algorithm, sig.KeyId), sig.Value))
                {
                    ErrorResponse = "Invalid signature on trust list!";
                    return false;
                }

                if (trustedHolderOfKey.TryGetValue(key.Id, out var trustedIdx))
                    signedHolderIndices.Add(trustedIdx);
            }

            var requiredConsensus = Math.Max(Curator.MinConsensus, Issuer.MinConsensus);
            if (signedHolderIndices.Count < requiredConsensus)
            {
                ErrorResponse = $"Trust list is signed by {signedHolderIndices.Count} trusted curator holder(s), requiring {requiredConsensus}!";
                return false;
            }

            if (!(SignedAt <= At && At <= ValidUntil))
            {
                ErrorResponse = "Trust list is not valid at the evaluation timestamp!";
                return false;
            }

            if (Previous is not null)
            {
                if (Previous.IssuerId != Issuer.Id)
                {
                    ErrorResponse = "Previous trust list state belongs to a different curator!";
                    return false;
                }

                if (Sequence != Previous.Sequence + 1 || Previous.Digest != this.Previous)
                {
                    ErrorResponse = "Trust list does not follow the previous sequence and digest!";
                    return false;
                }

                if (SignedAt < Previous.SignedAt)
                {
                    ErrorResponse = "Trust list signedAt precedes the previous trust list!";
                    return false;
                }
            }

            Verified = new VerifiedTrustList(
                           this,
                           Curator,
                           Digest,
                           Curator.Fingerprint,
                           requiredConsensus,
                           [ .. signedHolderIndices.Order() ]
                       );
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region Private Helpers

        private static String HolderGroupKey(POIPublicKey Key)
            => Key.Holder is String h && h.Length > 0 ? $"h:{h}" : "__unnamed__";

        private static Boolean TryVerifySignature(String        Algorithm,
                                                  POIPublicKey  Key,
                                                  Byte[]        Bytes,
                                                  String        Value)
        {
            try
            {
                if (!COSEAlgorithm.TryParse(Algorithm, out var algorithm) || algorithm.Name != Algorithm)
                    return false;

                var value = Convert.FromBase64String(Value);
                if (value.Length == 0 || Convert.ToBase64String(value) != Value)
                    return false;

                return algorithm.Verify(Bytes, value, Key.Key.ToPublicKey(), out _);
            }
            catch
            {
                return false;
            }
        }

        private static Boolean TryParseTimestamp(JObject                          Obj,
                                                 String                           Property,
                                                 out DateTimeOffset               Timestamp,
                                                 [NotNullWhen(false)] out String? ErrorResponse)
        {
            Timestamp = default;
            if (Obj[Property]?.Type != JTokenType.String ||
                Obj[Property]!.Value<String>() is not String text ||
                !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ||
                parsed.ToISO8601() != text)
            {
                ErrorResponse = $"The {Property} must be written as yyyy-MM-ddTHH:mm:ss.fffZ!";
                return false;
            }
            Timestamp     = parsed;
            ErrorResponse = null;
            return true;
        }

        private static Boolean TryParseEmbeddedKeyArray(JToken?                              Token,
                                                        Int32                                MaxCount,
                                                        out ImmutableArray<POIPublicKey>     Keys,
                                                        [NotNullWhen(false)] out String?     ErrorResponse)
        {
            Keys = [];
            if (Token is not JArray arr || arr.Count < 1 || arr.Count > MaxCount)
            {
                ErrorResponse = $"Expected 1 to {MaxCount} public keys!";
                return false;
            }

            var builder = ImmutableArray.CreateBuilder<POIPublicKey>(arr.Count);
            String? prevId = null;

            foreach (var item in arr)
            {
                if (item is not JObject keyObj)
                {
                    ErrorResponse = "Each public key in a trust list must be a JSON object!";
                    return false;
                }

                if (keyObj["@context"] is not null)
                {
                    ErrorResponse = "Embedded keys in a trust list must not carry '@context'!";
                    return false;
                }

                if (!POIPublicKey.TryParse(keyObj, out var parsedKey, out ErrorResponse))
                    return false;

                var canonicalKey = parsedKey.ToJSON();
                canonicalKey.Remove("@context");

                if (CanonicalJSON.Serialize(keyObj) != CanonicalJSON.Serialize(canonicalKey))
                {
                    ErrorResponse = "A key in a trust list is not in canonical POI written form!";
                    return false;
                }

                if (prevId is not null && String.CompareOrdinal(prevId, parsedKey.Id) >= 0)
                {
                    ErrorResponse = "Keys in a trust list must be strictly ordered by @id!";
                    return false;
                }

                prevId = parsedKey.Id;
                builder.Add(parsedKey);
            }

            Keys          = builder.ToImmutable();
            ErrorResponse = null;
            return true;
        }

        #endregion

    }


    /// <summary>
    /// Cryptographically verified <see cref="TrustList"/> (grants no trust until reviewed and explicitly selected).
    /// </summary>
    public sealed record VerifiedTrustList(TrustList              List,
                                           TrustListCuratorAnchor Curator,
                                           String                 ListDigest,
                                           String                 CuratorFingerprint,
                                           Byte                   RequiredConsensus,
                                           ImmutableArray<Int32>  SignedByHolderIndices);


    /// <summary>
    /// Existing local witness trust snapshot supplied to <see cref="TrustListReview.Create"/> for diff &amp; conflict checks.
    /// </summary>
    public sealed record LocalWitnessTrustState(String                  Id,
                                                String?                 Organization,
                                                ImmutableArray<String>  KeyIds,
                                                String?                 Fingerprint = null)
    {
        public static LocalWitnessTrustState FromTrustedWitness(TrustedWitness Witness, String? Organization = null)
            => new (Witness.Witness, Organization, [ Witness.Key.Id ]);

        public static IEnumerable<LocalWitnessTrustState> FromPublicationPolicy(WitnessPublicationPolicy Policy)
            => Policy.Witnesses.Select(w => new LocalWitnessTrustState(
                   w.Id,
                   w.Organization,
                   [ .. w.Keys.Select(k => k.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal) ]));
    }


    /// <summary>
    /// Review item for one candidate roaming-network trust anchor in a <see cref="TrustListReview"/>.
    /// </summary>
    public sealed record TrustListNetworkReview(String                  RoamingNetworkId,
                                                String                  PolicyId,
                                                String                  DiffStatus,
                                                Byte                    MinConsensus,
                                                Int32                   HolderCount,
                                                ImmutableArray<String>  URLs,
                                                String?                 OperatorId,
                                                ImmutableArray<String>  Jurisdictions,
                                                TrustListNetworkEntry   Entry);

    /// <summary>
    /// Review item for one candidate witness in a <see cref="TrustListReview"/>.
    /// </summary>
    public sealed record TrustListWitnessReview(String                  WitnessId,
                                                String                  Organization,
                                                String                  WitnessFingerprint,
                                                String                  DiffStatus,
                                                ImmutableArray<String>  Networks,
                                                ImmutableArray<String>  CheckpointKeyIds,
                                                ImmutableArray<String>  PublicationKeyIds,
                                                Int32?                  ClockErrorMs,
                                                DateTimeOffset          NotBefore,
                                                DateTimeOffset          NotAfter,
                                                TrustListWitnessEntry   Entry);


    /// <summary>
    /// Review-before-trust import proposal for a <see cref="VerifiedTrustList"/> (SPECIFICATION.md, section 13.4).
    /// </summary>
    public sealed class TrustListReview
    {

        public VerifiedTrustList                       Verified            { get; }
        public String                                  ListDigest          => Verified.ListDigest;
        public String                                  CuratorFingerprint  => Verified.CuratorFingerprint;
        public ImmutableArray<TrustListNetworkReview>  Networks            { get; }
        public ImmutableArray<TrustListWitnessReview>  Witnesses           { get; }

        private TrustListReview(VerifiedTrustList                       Verified,
                                ImmutableArray<TrustListNetworkReview>  Networks,
                                ImmutableArray<TrustListWitnessReview>  Witnesses)
        {
            this.Verified   = Verified;
            this.Networks   = Networks;
            this.Witnesses  = Witnesses;
        }

        public static TrustListReview Create(VerifiedTrustList                        Verified,
                                             IEnumerable<RoamingNetworkTrustAnchor>?  LocalAnchors   = null,
                                             IEnumerable<LocalWitnessTrustState>?     LocalWitnesses = null)
        {

            ArgumentNullException.ThrowIfNull(Verified);

            var localAnchorMap = new Dictionary<String, RoamingNetworkTrustAnchor>(StringComparer.Ordinal);
            foreach (var a in LocalAnchors ?? [])
                localAnchorMap[a.Id.ToString()] = a;

            var localWitList = (LocalWitnesses ?? []).ToArray();

            var netReviews = ImmutableArray.CreateBuilder<TrustListNetworkReview>(Verified.List.Networks.Length);
            foreach (var entry in Verified.List.Networks)
            {
                var rnId     = entry.TrustAnchor.Id.ToString();
                var policyId = entry.PolicyId;
                String diffStatus;

                if (!localAnchorMap.TryGetValue(rnId, out var existing))
                {
                    diffStatus = "new";
                }
                else if (TrustTransition.PolicyIdOf(existing) == policyId)
                {
                    diffStatus = "unchanged";
                }
                else
                {
                    var existingKeys  = existing.Holders.SelectMany(h => h).ToHashSet(StringComparer.Ordinal);
                    var candidateKeys = entry.TrustAnchor.Holders.SelectMany(h => h);
                    var hasOverlap    = candidateKeys.Any(existingKeys.Contains);

                    diffStatus = entry.TrustAnchor.MinConsensus < existing.MinConsensus || !hasOverlap
                                     ? "quorum-downgrade-warning"
                                     : "updated";
                }

                netReviews.Add(new TrustListNetworkReview(
                    rnId,
                    policyId,
                    diffStatus,
                    entry.TrustAnchor.MinConsensus,
                    entry.TrustAnchor.Holders.Count,
                    [ .. entry.TrustAnchor.URLs.Select(u => u.ToString()) ],
                    entry.OperatorId,
                    entry.Jurisdictions,
                    entry
                ));
            }

            var witReviews = ImmutableArray.CreateBuilder<TrustListWitnessReview>(Verified.List.Witnesses.Length);
            foreach (var entry in Verified.List.Witnesses)
            {
                var fp       = entry.Fingerprint;
                var allKeys  = entry.AllKeyIds;
                var keySet   = allKeys.ToHashSet(StringComparer.Ordinal);
                var sameId   = localWitList.FirstOrDefault(w => w.Id == entry.Id);

                var orgConflict =
                    (sameId?.Organization is String prevOrg && prevOrg != entry.Organization) ||
                    localWitList.Any(w => w.Organization is not null &&
                                          w.Organization != entry.Organization &&
                                          w.KeyIds.Any(keySet.Contains));

                String diffStatus;
                if (orgConflict)
                {
                    diffStatus = "organization-conflict-warning";
                }
                else if (sameId is null)
                {
                    diffStatus = "new";
                }
                else
                {
                    var unchanged = sameId.Fingerprint is not null
                                        ? sameId.Fingerprint == fp
                                        : sameId.KeyIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).SequenceEqual(allKeys, StringComparer.Ordinal);
                    diffStatus = unchanged ? "unchanged" : "updated";
                }

                witReviews.Add(new TrustListWitnessReview(
                    entry.Id,
                    entry.Organization,
                    fp,
                    diffStatus,
                    entry.Networks,
                    [ .. entry.CheckpointKeys. Select(k => k.Id) ],
                    [ .. entry.PublicationKeys.Select(k => k.Id) ],
                    entry.ClockErrorMs,
                    entry.NotBefore,
                    entry.NotAfter,
                    entry
                ));
            }

            return new TrustListReview(Verified, netReviews.ToImmutable(), witReviews.ToImmutable());

        }

        /// <summary>
        /// Materializes an explicit user/caller selection into local trust anchors, checkpoint witnesses, and
        /// price-publication policies. Selecting nothing imports nothing; warning entries are refused unless
        /// <paramref name="AllowWarnings"/> is true.
        /// </summary>
        public Boolean TryApplySelection([NotNullWhen(true)]  out MaterializedTrustSelection? Selection,
                                         [NotNullWhen(false)] out String?                     ErrorResponse,
                                         IEnumerable<String>?                                 ApprovedNetworkIds = null,
                                         IEnumerable<String>?                                 ApprovedWitnessIds = null,
                                         Boolean                                              AllowWarnings      = false)
        {

            Selection = null;

            var byNetId = Networks. ToDictionary(n => n.RoamingNetworkId, StringComparer.Ordinal);
            var byWitId = Witnesses.ToDictionary(w => w.WitnessId,        StringComparer.Ordinal);

            var approvedNets = ImmutableDictionary.CreateBuilder<String, RoamingNetworkTrustAnchor>(StringComparer.Ordinal);
            var seenNets     = new HashSet<String>(StringComparer.Ordinal);

            foreach (var netId in ApprovedNetworkIds ?? [])
            {
                if (netId is null || !seenNets.Add(netId) || !byNetId.TryGetValue(netId, out var item))
                {
                    ErrorResponse = "Unknown or duplicate approved network id!";
                    return false;
                }

                if (item.DiffStatus == "quorum-downgrade-warning" && !AllowWarnings)
                {
                    ErrorResponse = "Refusing to import network with quorum-downgrade-warning without allowWarnings!";
                    return false;
                }

                approvedNets[netId] = item.Entry.TrustAnchor;
            }

            var approvedWits = ImmutableArray.CreateBuilder<TrustListWitnessEntry>();
            var seenWits     = new HashSet<String>(StringComparer.Ordinal);

            foreach (var witId in ApprovedWitnessIds ?? [])
            {
                if (witId is null || !seenWits.Add(witId) || !byWitId.TryGetValue(witId, out var item))
                {
                    ErrorResponse = "Unknown or duplicate approved witness id!";
                    return false;
                }

                if (item.DiffStatus == "organization-conflict-warning" && !AllowWarnings)
                {
                    ErrorResponse = "Refusing to import witness with organization-conflict-warning without allowWarnings!";
                    return false;
                }

                approvedWits.Add(item.Entry);
            }

            Selection     = new MaterializedTrustSelection(approvedNets.ToImmutable(), approvedWits.ToImmutable());
            ErrorResponse = null;
            return true;

        }

    }


    /// <summary>
    /// Materialized local verifier configuration produced after explicit review and selection of a <see cref="TrustList"/>.
    /// </summary>
    public sealed class MaterializedTrustSelection
    {

        public ImmutableDictionary<String, RoamingNetworkTrustAnchor>  TrustAnchors    { get; }
        public ImmutableArray<TrustListWitnessEntry>                   Witnesses       { get; }

        internal MaterializedTrustSelection(ImmutableDictionary<String, RoamingNetworkTrustAnchor>  TrustAnchors,
                                            ImmutableArray<TrustListWitnessEntry>                   Witnesses)
        {
            this.TrustAnchors = TrustAnchors;
            this.Witnesses    = Witnesses;
        }

        /// <summary>
        /// Checkpoint <see cref="TrustedWitness"/> entries for <paramref name="RoamingNetworkId"/> (sections 10.2, 14.2, 14.11).
        /// </summary>
        public ImmutableArray<TrustedWitness> CheckpointWitnessesFor(String RoamingNetworkId)
            => [ .. Witnesses.Where(w => w.Networks.Contains(RoamingNetworkId, StringComparer.Ordinal)).
                              SelectMany(w => w.CheckpointKeys.Select(key => new TrustedWitness(w.Id, key))) ];

        /// <summary>
        /// Builds a validated <see cref="WitnessPublicationPolicy"/> for <paramref name="RoamingNetworkId"/> (section 14.6).
        /// </summary>
        public Boolean TryCreatePublicationPolicy(String                                              RoamingNetworkId,
                                                  Byte                                                RequiredOrganizations,
                                                  [NotNullWhen(true)]  out WitnessPublicationPolicy?  Policy,
                                                  [NotNullWhen(false)] out String?                    ErrorResponse)
        {

            var matching = Witnesses.Where(w => w.Networks.Contains(RoamingNetworkId, StringComparer.Ordinal) &&
                                                w.PublicationKeys.Length > 0).
                                     ToArray();

            var policyJson = new JObject(
                new JProperty("@context",              WitnessPublicationPolicy.JSONLDContext),
                new JProperty("requiredOrganizations", RequiredOrganizations),
                new JProperty("witnesses",             new JArray(matching.Select(w => new JObject(
                    new JProperty("id",           w.Id),
                    new JProperty("organization", w.Organization),
                    new JProperty("role",         WitnessPublicationPolicy.WitnessRole),
                    new JProperty("networks",     new JArray(w.Networks.Take(32))),
                    new JProperty("keys",         new JArray(w.PublicationKeys.Select(k => {
                        var kj = k.ToJSON();
                        kj.Remove("@context");
                        if (kj["usages"] is null)
                            kj["usages"] = new JArray(POIKeyUsages.WitnessPublications);
                        return kj;
                    }))),
                    new JProperty("notBefore",    w.NotBefore.ToISO8601()),
                    new JProperty("notAfter",     w.NotAfter. ToISO8601()),
                    new JProperty("clockErrorMs", w.ClockErrorMs ?? 0),
                    new JProperty("endpoints",    new JArray(w.ReceiptEndpoints))
                ))))
            );

            return WitnessPublicationPolicy.TryParse(policyJson, out Policy, out ErrorResponse);

        }

    }

}

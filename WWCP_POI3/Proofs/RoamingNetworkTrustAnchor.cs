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
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    public static class RoamingNetworkTrustAnchorExtensions
    {

        /// <summary>
        /// The trust anchor of the given roaming network as the given key statement states its keys, their holders and its
        /// quorum, with the given URLs of the roaming network, the preferred one first, or, given none, with the URLs the
        /// roaming network names itself, and its name and description.
        /// </summary>
        public static RoamingNetworkTrustAnchor CreateTrustAnchor(this RoamingNetwork          RoamingNetwork,
                                                                  RoamingNetworkKeyStatement   KeyStatement,
                                                                  params IEnumerable<URL>      URLs)

            => new (KeyStatement.RoamingNetworkId,
                    URLs.Any() ? URLs : RoamingNetwork.URLs,
                    KeyStatement.Holders,
                    KeyStatement.MinConsensus,
                    RoamingNetwork.Name,
                    RoamingNetwork.Description);

    }


    /// <summary>
    /// What an app trusts of a roaming network (SPECIFICATION.md, section 8.6): where its proofs come from, one URL or
    /// more, so that it still finds them when one server is down; the @ids of the identity keys of its operator, their
    /// SHA-256 thumbprints, per holder, and how many holders of them sign, its minConsensus; with its name and its
    /// description, to show. For a QR code, e.g. on the website or in the documents of the roaming network operator, as the
    /// text WWCP/TA-2: and the Base45 of its deterministic CBOR [RFC 9285], or, without name and description, as one URL:
    /// https://hub.example/poi/RNs/rn1?keys=a1…,b1…;b2…,c3…&amp;minConsensus=2&amp;alsoAt=https%3A%2F%2Fmirror.example%2Fpoi%2FRNs%2Frn1,
    /// the holders separated by commas, the keys of one holder by semicolons. Only the thumbprints, which of them one holder
    /// holds, and the minConsensus are trusted; the keys themselves come with every proof, in the key statement and the
    /// operator it gives. A key statement counts the holders the trust anchor names, not those it names itself.
    /// </summary>
    public sealed class RoamingNetworkTrustAnchor
    {

        #region Data

        /// <summary>
        /// The query parameter naming the @ids of the identity keys: the holders separated by commas, the keys of one holder
        /// by semicolons.
        /// </summary>
        public const String IdentityKeysParameter  = "keys";

        /// <summary>
        /// The query parameter naming the minConsensus, unless one.
        /// </summary>
        public const String MinConsensusParameter  = "minConsensus";

        /// <summary>
        /// The query parameter naming a further URL of the roaming network, escaped, once for each.
        /// </summary>
        public const String AlsoAtParameter        = "alsoAt";

        /// <summary>
        /// What the text of a QR code of a trust anchor starts with, before the Base45 of its CBOR.
        /// </summary>
        public const String QRCodePrefix           = "WWCP/TA-2:";

        /// <summary>
        /// The beginning of the QR code of a trust anchor of any version, WWCP/TA-n:.
        /// </summary>
        private static readonly Regex AnyQRCodePrefix = new (@"^WWCP/TA-[0-9]+:", RegexOptions.CultureInvariant);

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext          = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/trustAnchor/v2";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The property of the identification of the roaming network.
            /// </summary>
            public const String  Id            = "@id";

            /// <summary>
            /// The property of its JSON-LD context.
            /// </summary>
            public const String  Context       = "@context";

            /// <summary>
            /// The property of the multilingual name of the roaming network, to show.
            /// </summary>
            public const String  Name          = "name";

            /// <summary>
            /// The property of the multilingual description of the roaming network, to show.
            /// </summary>
            public const String  Description   = "description";

            /// <summary>
            /// The property of the URLs of the roaming network, ~/RNs/{RN_Id}, below which its proofs are served: the
            /// preferred one first.
            /// </summary>
            public const String  URLs          = "urls";

            /// <summary>
            /// The property of the @ids of the identity keys of the roaming network operator, one entry per holder: the @id
            /// of its key, or the array of the @ids of its keys where it holds several; hexadecimal in JSON, the bytes in
            /// CBOR.
            /// </summary>
            public const String  Keys          = "keys";

            /// <summary>
            /// The property of how many holders of the identity keys sign a key statement, written unless one.
            /// </summary>
            public const String  MinConsensus  = POIPartyKeys.MinConsensusProperty;

        }

        #endregion


        /// <summary>
        /// The URLs of the roaming network, ~/RNs/{RN_Id}, below which its proofs are served, the preferred one first: an
        /// app tries the next when one does not answer. The proofs are signed, so no server needs to be trusted.
        /// </summary>
        public ImmutableArray<URL>     URLs            { get; }

        /// <summary>
        /// The roaming network, the last segment of its URLs.
        /// </summary>
        public RoamingNetwork_Id       Id              { get; }

        /// <summary>
        /// The SHA-256 thumbprints of the identity keys of the roaming network operator as lowercase hex, per holder: the
        /// keys of each in their order, the holders in the order of their first keys.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<String>>  Holders  { get; }

        /// <summary>
        /// The SHA-256 thumbprints of the identity keys of the roaming network operator as lowercase hex, of all holders.
        /// </summary>
        public ImmutableArray<String>  Keys            { get; }

        /// <summary>
        /// How many holders of the identity keys must sign a key statement, and of the signing keys it states attest a
        /// version: the minConsensus of the roaming network operator (SPECIFICATION.md, section 4.1).
        /// </summary>
        public Byte                    MinConsensus    { get; }

        /// <summary>
        /// The multilingual name of the roaming network, to show; not trusted.
        /// </summary>
        public ImmutableI18NString     Name            { get; }

        /// <summary>
        /// The multilingual description of the roaming network, to show; not trusted.
        /// </summary>
        public ImmutableI18NString     Description     { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a trust anchor of the given roaming network and its URLs, ~/RNs/{RN_Id}, the preferred one first, the
        /// @ids of the identity keys of its operator, each of a holder of its own, and its minConsensus, with the name and
        /// description of the roaming network.
        /// </summary>
        /// <exception cref="ArgumentException">A URL is not an http or https URL of the roaming network, ~/RNs/{RN_Id} without a query, or given twice; an @id is not a thumbprint, or the minConsensus not from 1 to the number of holders.</exception>
        public RoamingNetworkTrustAnchor(RoamingNetwork_Id       Id,
                                         IEnumerable<URL>        URLs,
                                         ImmutableArray<String>  Keys,
                                         Byte                    MinConsensus   = 1,
                                         ImmutableI18NString?    Name           = null,
                                         ImmutableI18NString?    Description    = null)

            : this(Id,
                   URLs,
                   Keys.Select(key => (IEnumerable<String>) [ key ]),
                   MinConsensus,
                   Name,
                   Description)

        { }

        /// <summary>
        /// Create a trust anchor of the given roaming network and its URLs, ~/RNs/{RN_Id}, the preferred one first, the
        /// @ids of the identity keys of its operator per holder and its minConsensus, with the name and description of the
        /// roaming network.
        /// </summary>
        /// <exception cref="ArgumentException">A URL is not an http or https URL of the roaming network, ~/RNs/{RN_Id} without a query, or given twice; an @id is not a thumbprint or given twice, a holder without keys, or the minConsensus not from 1 to the number of holders.</exception>
        public RoamingNetworkTrustAnchor(RoamingNetwork_Id                  Id,
                                         IEnumerable<URL>                   URLs,
                                         IEnumerable<IEnumerable<String>>   Holders,
                                         Byte                               MinConsensus   = 1,
                                         ImmutableI18NString?               Name           = null,
                                         ImmutableI18NString?               Description    = null)
        {

            var urls = URLs?.ToImmutableArray() ?? [];

            if (!TryCheck(urls, Holders, MinConsensus, out var roamingNetworkId, out var holders, out var error))
                throw new ArgumentException(error);

            if (!String.Equals(roamingNetworkId.ToString(), Id.ToString(), StringComparison.Ordinal))
                throw new ArgumentException($"The URLs of the trust anchor of the roaming network '{Id}' are those of '{roamingNetworkId}'!");

            this.Id            = Id;
            this.URLs          = urls;
            this.Holders       = holders;
            this.Keys          = [ .. holders.SelectMany(keys => keys) ];
            this.MinConsensus  = MinConsensus;
            this.Name          = Name        ?? ImmutableI18NString.Empty;
            this.Description   = Description ?? ImmutableI18NString.Empty;

        }

        #endregion


        #region ToJSON()

        /// <summary>
        /// The JSON representation of this trust anchor: the @ids of the identity keys as 64 lowercase hexadecimal digits,
        /// one entry per holder, an array where it holds several.
        /// </summary>
        public JObject ToJSON()
        {

            var json = JSONObject.Create(

                                 new JProperty(PropertyKeys.Id,             Id.         ToString()),
                                 new JProperty(PropertyKeys.Context,        JSONLDContext),
                                 new JProperty(PropertyKeys.URLs,           new JArray(URLs.Select(url => url.ToString()))),
                                 new JProperty(PropertyKeys.Keys,           KeysJSON()),

                           Name.IsNotNullOrEmpty()
                               ? new JProperty(PropertyKeys.Name,           Name.       ToJSON())
                               : null,

                           Description.IsNotNullOrEmpty()
                               ? new JProperty(PropertyKeys.Description,    Description.ToJSON())
                               : null,

                           MinConsensus > 1
                               ? new JProperty(PropertyKeys.MinConsensus,   MinConsensus)
                               : null

                       );

            return json;

        }

        #endregion

        #region KeysJSON()

        /// <summary>
        /// The @ids of the identity keys as the JSON representation names them: one entry per holder, the @id of its key, or
        /// the array of the @ids of its keys where it holds several.
        /// </summary>
        public JArray KeysJSON()

            => new (Holders.Select(keys => keys.Count == 1
                                               ? (JToken) new JValue(keys[0])
                                               : new JArray(keys)));

        #endregion

        #region ToCBOR()

        /// <summary>
        /// The CBOR representation of this trust anchor, for a QR code: the keys and values of its JSON representation, the
        /// @ids of the identity keys as their 32 bytes. Write it with CBORWriterOptions.Canonical for deterministic bytes.
        /// </summary>
        public CBORValue ToCBOR()
        {

            static CBORValue BytesOf(String Id)
                => CBORValue.FromBytes(Convert.FromHexString(Id));

            var cbor = new CBORMap {
                           { CBORValue.FromText(PropertyKeys.Id),       CBORValue.FromText (Id.ToString())  },
                           { CBORValue.FromText(PropertyKeys.Context),  CBORValue.FromText (JSONLDContext)  },
                           { CBORValue.FromText(PropertyKeys.URLs),     CBORValue.FromArray(URLs.Select(url => CBORValue.FromText(url.ToString()))) },
                           { CBORValue.FromText(PropertyKeys.Keys),     CBORValue.FromArray(Holders.Select(keys => keys.Count == 1
                                                                                                                    ? BytesOf(keys[0])
                                                                                                                    : CBORValue.FromArray(keys.Select(BytesOf)))) }
                       };

            if (Name.       IsNotNullOrEmpty())
                cbor.Add(CBORValue.FromText(PropertyKeys.Name),           Name.       ToCBOR());

            if (Description.IsNotNullOrEmpty())
                cbor.Add(CBORValue.FromText(PropertyKeys.Description),    Description.ToCBOR());

            if (MinConsensus > 1)
                cbor.Add(CBORValue.FromText(PropertyKeys.MinConsensus),   CBORValue.FromUInt64(MinConsensus));

            return cbor;

        }

        #endregion

        #region ToURL()

        /// <summary>
        /// The URL for a QR code: the preferred URL of the roaming network with the @ids of the identity keys, the holders
        /// separated by commas, the keys of one holder by semicolons, the minConsensus, unless one, and the further URLs,
        /// unless none, each escaped; without name and description.
        /// </summary>
        public String ToURL()

            => $"{URLs[0]}?{IdentityKeysParameter}={String.Join(",", Holders.Select(keys => String.Join(";", keys)))}" +
               (MinConsensus > 1 ? $"&{MinConsensusParameter}={MinConsensus}" : "") +
               String.Concat(URLs.Skip(1).Select(url => $"&{AlsoAtParameter}={Uri.EscapeDataString(url.ToString())}"));

        #endregion

        #region ToQRCode()

        /// <summary>
        /// The text of a QR code of this trust anchor: WWCP/TA-2: and the Base45 of its deterministic CBOR [RFC 9285], all of
        /// it of the alphanumeric mode of QR codes.
        /// </summary>
        public String ToQRCode()

            => QRCodePrefix + ToCBOR().ToByteArray(CBORWriterOptions.Canonical).ToBase45();

        #endregion


        #region (static) TryParse (URL,  out TrustAnchor, out ErrorResponse)

        /// <summary>
        /// Try to parse the given URL of a trust anchor: the preferred URL of the roaming network, ~/RNs/{RN_Id}, with the
        /// @ids of the identity keys, the holders separated by commas, the keys of one holder by semicolons, the
        /// minConsensus, unless one, and its further URLs, unless none, as its query, e.g.
        /// https://hub.example/poi/RNs/rn1?keys=a1…,b1…;b2…,c3…&amp;minConsensus=2&amp;alsoAt=https%3A%2F%2Fmirror.example%2Fpoi%2FRNs%2Frn1.
        /// </summary>
        public static Boolean TryParse(URL                                                  URL,
                                       [NotNullWhen(true)]  out RoamingNetworkTrustAnchor?  TrustAnchor,
                                       [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            TrustAnchor = null;

            // The URL of the roaming network, below which its proofs are served, is the one without the query.
            var text     = URL.ToString();
            var queryAt  = text.IndexOfAny([ '?', '#' ]);

            if (!URL.TryParse(queryAt < 0 ? text : text[..queryAt], out var roamingNetworkURL))
            {
                ErrorResponse = "A trust anchor is the URL of its roaming network, ~/RNs/{RN_Id}, with the @ids of its identity keys as its query!";
                return false;
            }

            // The query as written: the further URLs are escaped once, and read so.
            var fragmentAt    = text.IndexOf('#');
            var query         = queryAt < 0 || text[queryAt] != '?' ? "" : text[(queryAt + 1)..(fragmentAt < 0 ? text.Length : fragmentAt)];

            var parameters    = query.Split('&', StringSplitOptions.RemoveEmptyEntries).
                                    Select (parameter => parameter.Split('=', 2)).
                                    ToArray();

            var identityKeys  = parameters.Where(parameter => parameter.Length == 2 && parameter[0] == IdentityKeysParameter).ToArray();
            var minConsensus  = parameters.Where(parameter => parameter.Length == 2 && parameter[0] == MinConsensusParameter).ToArray();
            var alsoAt        = parameters.Where(parameter => parameter.Length == 2 && parameter[0] == AlsoAtParameter).      ToArray();

            if (identityKeys.Length != 1)
            {
                ErrorResponse = $"A trust anchor names the identity keys once: ?{IdentityKeysParameter}=…!";
                return false;
            }

            Byte quorum = 1;

            if (minConsensus.Length > 1 ||
               (minConsensus.Length == 1 && (!Byte.TryParse(minConsensus[0][1], out quorum) || quorum.ToString() != minConsensus[0][1])))
            {
                ErrorResponse = $"A trust anchor names its {MinConsensusParameter} at most once, as a whole number from 1 to {Byte.MaxValue}!";
                return false;
            }

            var urls = new List<URL> { roamingNetworkURL };

            foreach (var further in alsoAt.Select(parameter => parameter[1]))
            {

                var written = POINetworkURLs.Unescape(further);

                if (!TryReadURL(written, $"A further URL of a trust anchor, '{written ?? further}', is no URL!", out var furtherURL, out ErrorResponse))
                    return false;

                urls.Add(furtherURL);

            }

            var holders = Uri.UnescapeDataString(identityKeys[0][1]).Split(',').Select(keys => keys.Split(';')).ToArray();

            if (!TryCheck(urls, holders, quorum, out var rnId, out _, out ErrorResponse))
                return false;

            TrustAnchor = new RoamingNetworkTrustAnchor(rnId, urls, holders, quorum);
            return true;

        }

        #endregion

        #region (static) TryParse (Text, out TrustAnchor, out ErrorResponse)

        /// <summary>
        /// Try to parse the given text of a trust anchor, e.g. as scanned from a QR code: WWCP/TA-2: and the Base45 of its
        /// CBOR, or else its URL.
        /// </summary>
        public static Boolean TryParse(String                                               Text,
                                       [NotNullWhen(true)]  out RoamingNetworkTrustAnchor?  TrustAnchor,
                                       [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            TrustAnchor = null;

            var text = Text?.Trim() ?? "";

            if (!text.StartsWith(QRCodePrefix, StringComparison.Ordinal))
            {

                // The QR code of another version is no URL to read the keys from.
                if (AnyQRCodePrefix.Match(text) is { Success: true } otherVersion)
                {
                    ErrorResponse = $"A trust anchor of another version, '{otherVersion.Value}', is not read: its QR code starts with '{QRCodePrefix}'!";
                    return false;
                }

                if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("http://",  StringComparison.OrdinalIgnoreCase))
                {

                    if (!POINetworkURLs.IsWellWritten(text, OfATrustAnchor, out ErrorResponse))
                        return false;

                    if (URL.TryParse(text, out var url))
                        return TryParse(url, out TrustAnchor, out ErrorResponse);

                }

                ErrorResponse = $"A trust anchor is the text of its QR code, '{QRCodePrefix}' and the Base45 of its CBOR, or its URL!";
                return false;

            }

            if (!text[QRCodePrefix.Length..].TryParseBASE45(out var bytes, out var base45Error))
            {
                ErrorResponse = "The QR code of a trust anchor is not Base45: " + base45Error;
                return false;
            }

            CBORValue cbor;

            try
            {
                cbor = CBORValue.Parse(bytes);
            }
            catch (Exception e)
            {
                ErrorResponse = "The QR code of a trust anchor is no CBOR: " + e.Message;
                return false;
            }

            // One trust anchor has one QR code.
            if (!CBORValue.TryParse(bytes, out _, out var cborError, CBORReaderOptions.Canonical))
            {
                ErrorResponse = "The QR code of a trust anchor is no deterministic CBOR: " + cborError;
                return false;
            }

            return TryParse(cbor, out TrustAnchor, out ErrorResponse);

        }

        #endregion

        #region (static) TryParse (JSON, out TrustAnchor, out ErrorResponse)

        /// <summary>
        /// Try to parse the given JSON representation of a trust anchor.
        /// </summary>
        public static Boolean TryParse(JObject                                              JSON,
                                       [NotNullWhen(true)]  out RoamingNetworkTrustAnchor?  TrustAnchor,
                                       [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            TrustAnchor    = null;
            ErrorResponse  = null;

            try
            {

                if (JSON[PropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of a trust anchor must be '{JSONLDContext}'!";
                    return false;
                }

                if (JSON[PropertyKeys.Id] is JToken idJSON && idJSON.Type != JTokenType.String)
                {
                    ErrorResponse = "The roaming network of a trust anchor must be a text!";
                    return false;
                }

                if (!JSON.ParseMandatory(PropertyKeys.Id,
                                         "roaming network identification",
                                         RoamingNetwork_Id.TryParse,
                                         out RoamingNetwork_Id _,
                                         out ErrorResponse))
                {
                    return false;
                }

                var urls = new List<URL>();

                if (JSON[PropertyKeys.URLs] is not JArray urlsJSON)
                {
                    ErrorResponse = "A trust anchor names the absolute URLs of its roaming network!";
                    return false;
                }

                foreach (var urlJSON in urlsJSON)
                {

                    if (!TryReadURL(urlJSON.Type == JTokenType.String ? urlJSON.Value<String>() : null,
                                    "A trust anchor names the absolute URLs of its roaming network!",
                                    out var url,
                                    out ErrorResponse))
                    {
                        return false;
                    }

                    urls.Add(url);

                }

                // One entry per holder: the @id of its key, or the array of the @ids of its keys.
                if (JSON[PropertyKeys.Keys] is not JArray identityKeysJSON ||
                    identityKeysJSON.Any(holder => holder.Type != JTokenType.String &&
                                                   !(holder is JArray keys && keys.Count > 0 && keys.All(id => id.Type == JTokenType.String))))
                {
                    ErrorResponse = "A trust anchor names the identity keys of the roaming network operator by their @ids, per holder!";
                    return false;
                }

                var holders = identityKeysJSON.Select(holder => holder is JArray keys
                                                                    ? keys.Select(id => id.Value<String>()!)
                                                                    : [ holder.Value<String>()! ]);

                Byte minConsensus = 1;

                if (JSON[PropertyKeys.MinConsensus] is JToken minConsensusJSON)
                {

                    if (minConsensusJSON.Type != JTokenType.Integer || minConsensusJSON.Value<Int64>() is < 1 or > Byte.MaxValue)
                    {
                        ErrorResponse = $"The {PropertyKeys.MinConsensus} of a trust anchor must be a whole number from 1 to {Byte.MaxValue}!";
                        return false;
                    }

                    minConsensus = (Byte) minConsensusJSON.Value<Int64>();

                }

                ImmutableI18NString? name         = null;
                ImmutableI18NString? description  = null;

                // ImmutableI18NString leaves out what is no text.
                if (new[] { JSON[PropertyKeys.Name], JSON[PropertyKeys.Description] }.
                        OfType<JObject>().
                        Any(texts => texts.Properties().Any(text => text.Value.Type != JTokenType.String)))
                {
                    ErrorResponse = "The name and the description of a trust anchor are multilingual texts!";
                    return false;
                }

                if ((JSON[PropertyKeys.Name]        is JToken nameJSON        && (nameJSON        is not JObject nameObject        || !ImmutableI18NString.TryParse(nameObject,        out name,        out ErrorResponse))) ||
                    (JSON[PropertyKeys.Description] is JToken descriptionJSON && (descriptionJSON is not JObject descriptionObject || !ImmutableI18NString.TryParse(descriptionObject, out description, out ErrorResponse))))
                {
                    ErrorResponse ??= "The name and the description of a trust anchor are multilingual texts!";
                    return false;
                }

                return TryCreate(JSON[PropertyKeys.Id]!.Value<String>()!,
                                 urls,
                                 holders,
                                 minConsensus,
                                 name,
                                 description,
                                 out TrustAnchor,
                                 out ErrorResponse);

            }
            catch (Exception e)
            {
                TrustAnchor    = null;
                ErrorResponse  = "Invalid trust anchor: " + e.Message;
                return false;
            }

        }

        #endregion

        #region (static) TryParse (CBOR, out TrustAnchor, out ErrorResponse)

        /// <summary>
        /// Try to parse the given CBOR representation of a trust anchor: the keys and values of its JSON representation,
        /// the @ids of the identity keys as their 32 bytes.
        /// </summary>
        public static Boolean TryParse(CBORValue                                           CBOR,
                                       [NotNullWhen(true)]  out RoamingNetworkTrustAnchor?  TrustAnchor,
                                       [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            TrustAnchor = null;

            if (CBOR.Kind != CBORValueKind.Map)
            {
                ErrorResponse = "The CBOR representation of a trust anchor must be a map!";
                return false;
            }

            var values = new Dictionary<String, CBORValue>(StringComparer.Ordinal);

            foreach (var (key, value) in CBOR.AsMap())
            {

                if (!key.TryGetText(out var property))
                {
                    ErrorResponse = "The CBOR representation of a trust anchor must be a map with text keys!";
                    return false;
                }

                if (!values.TryAdd(property, value))
                {
                    ErrorResponse = $"The CBOR representation of a trust anchor names '{property}' twice!";
                    return false;
                }

            }

            if (values.TryGetValue(PropertyKeys.Context, out var context) &&
                !(context.TryGetText(out var contextText) && contextText == JSONLDContext))
            {
                ErrorResponse = $"The JSON-LD context of a trust anchor must be '{JSONLDContext}'!";
                return false;
            }

            if (!values.TryGetValue(PropertyKeys.Id, out var idCBOR) ||
                !idCBOR.TryGetText(out var idText) ||
                !RoamingNetwork_Id.TryParse(idText, out RoamingNetwork_Id _))
            {
                ErrorResponse = "A trust anchor names its roaming network by its identification!";
                return false;
            }

            if (!values.TryGetValue(PropertyKeys.URLs, out var urlsCBOR) ||
                urlsCBOR.Kind != CBORValueKind.Array)
            {
                ErrorResponse = "A trust anchor names the absolute URLs of its roaming network!";
                return false;
            }

            var urls = new List<URL>();

            foreach (var urlCBOR in urlsCBOR.AsArray())
            {

                if (!TryReadURL(urlCBOR.TryGetText(out var urlText) ? urlText : null,
                                "A trust anchor names the absolute URLs of its roaming network!",
                                out var url,
                                out ErrorResponse))
                {
                    return false;
                }

                urls.Add(url);

            }

            if (!values.TryGetValue(PropertyKeys.Keys, out var keysCBOR) ||
                keysCBOR.Kind != CBORValueKind.Array)
            {
                ErrorResponse = "The identity keys of a trust anchor must be an array, one entry per holder!";
                return false;
            }

            // One entry per holder: the thumbprint of its key, or the array of the thumbprints of its keys.
            var holders = new List<String[]>();

            foreach (var holder in keysCBOR.AsArray())
            {

                var thumbprints = holder.Kind == CBORValueKind.Array ? holder.AsArray().ToArray() : [ holder ];
                var keys        = new List<String>();

                foreach (var id in thumbprints)
                {

                    if (!id.TryGetBytes(out var thumbprint) || thumbprint.Length != 32)
                    {
                        ErrorResponse = "The identity keys of a trust anchor must be their SHA-256 thumbprints, 32 bytes each, per holder!";
                        return false;
                    }

                    keys.Add(Convert.ToHexStringLower(thumbprint));

                }

                holders.Add([ .. keys ]);

            }

            Byte minConsensus = 1;

            if (values.TryGetValue(PropertyKeys.MinConsensus, out var minConsensusCBOR))
            {

                if (!minConsensusCBOR.TryGetUInt64(out var quorum) || quorum is < 1 or > Byte.MaxValue)
                {
                    ErrorResponse = $"The {PropertyKeys.MinConsensus} of a trust anchor must be a whole number from 1 to {Byte.MaxValue}!";
                    return false;
                }

                minConsensus = (Byte) quorum;

            }

            ImmutableI18NString? name         = null;
            ImmutableI18NString? description  = null;

            if (values.TryGetValue(PropertyKeys.Name, out var nameCBOR))
            {
                if (!I18NString.TryParse(nameCBOR, out var nameText, out ErrorResponse))
                    return false;
                name = new ImmutableI18NString(nameText);
            }

            if (values.TryGetValue(PropertyKeys.Description, out var descriptionCBOR))
            {
                if (!I18NString.TryParse(descriptionCBOR, out var descriptionText, out ErrorResponse))
                    return false;
                description = new ImmutableI18NString(descriptionText);
            }

            return TryCreate(idText,
                             urls,
                             holders,
                             minConsensus,
                             name,
                             description,
                             out TrustAnchor,
                             out ErrorResponse);

        }

        #endregion


        #region (private static) TryCreate(Id, URLs, Holders, MinConsensus, Name, Description, out TrustAnchor, out ErrorResponse)

        /// <summary>
        /// The trust anchor of the given values as its JSON or CBOR representation names them: checked as the constructor
        /// checks them, and the roaming network, as written, the one its URLs name.
        /// </summary>
        private static Boolean TryCreate(String                                               Id,
                                         IReadOnlyList<URL>                                   URLs,
                                         IEnumerable<IEnumerable<String>>                     Holders,
                                         Byte                                                 MinConsensus,
                                         ImmutableI18NString?                                 Name,
                                         ImmutableI18NString?                                 Description,
                                         [NotNullWhen(true)]  out RoamingNetworkTrustAnchor?  TrustAnchor,
                                         [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            TrustAnchor = null;

            if (!TryCheck(URLs, Holders, MinConsensus, out var rnId, out var holders, out ErrorResponse))
                return false;

            if (!String.Equals(Id, rnId.ToString(), StringComparison.Ordinal))
            {
                ErrorResponse = $"The trust anchor of the roaming network '{Id}' names the URL of '{rnId}'!";
                return false;
            }

            TrustAnchor = new RoamingNetworkTrustAnchor(rnId, URLs, holders, MinConsensus, Name, Description);
            return true;

        }

        #endregion

        #region (private static) TryCheck(URLs, Holders, MinConsensus, out RoamingNetworkId, out OrderedHolders, out ErrorResponse)

        /// <summary>
        /// Whether the given URLs, at least one, each once, are http or https URLs of one roaming network, ~/RNs/{RN_Id}
        /// without a query, written alike in each, and the given @ids, per holder, thumbprints of a quorum of the given minConsensus: each @id
        /// once, every holder with at least one; the keys of each holder in their order, the holders in the order of their
        /// first keys.
        /// </summary>
        private static Boolean TryCheck(IReadOnlyList<URL>                                URLs,
                                        IEnumerable<IEnumerable<String>>                  Holders,
                                        Byte                                              MinConsensus,
                                        out RoamingNetwork_Id                             RoamingNetworkId,
                                        out String[][]                                    OrderedHolders,
                                        [NotNullWhen(false)] out String?                  ErrorResponse)
        {

            RoamingNetworkId  = default;
            OrderedHolders    = [ .. (Holders ?? []).Select (keys    => (String[]) [ .. (keys ?? []).Order(StringComparer.Ordinal) ]).
                                                     OrderBy(holder  => holder.Length == 0 ? "" : holder[0], StringComparer.Ordinal) ];

            var ids            = OrderedHolders.SelectMany(keys => keys).ToArray();

            if (URLs.Count == 0)
            {
                ErrorResponse = "A trust anchor names at least one URL of its roaming network!";
                return false;
            }

            if (URLs.Select(url => url.ToString()).Distinct(StringComparer.Ordinal).Count() != URLs.Count)
            {
                ErrorResponse = "A trust anchor names each URL of its roaming network once!";
                return false;
            }

            String? networkId  = null;

            for (var index = 0; index < URLs.Count; index++)
            {

                var url = URLs[index];

                if (!IsHTTP(url))
                {
                    ErrorResponse = $"The URL '{url}' of a trust anchor is no http or https URL!";
                    return false;
                }

                if (!POINetworkURLs.IsWellWritten(url.ToString(), OfATrustAnchor, out ErrorResponse))
                    return false;

                var segments = url.Path.ToString().TrimEnd('/').Split('/');

                if (url.QueryString is not null || url.Fragment is not null ||
                    segments.Length < 2 || segments[^2] != "RNs" ||
                    POINetworkURLs.Unescape(segments[^1]) is not { Length: > 0 } urlNetworkId)
                {
                    ErrorResponse = $"The URL '{url}' of a trust anchor is not the one of a roaming network, ~/RNs/{{RN_Id}}, without a query!";
                    return false;
                }

                networkId ??= urlNetworkId;

                if (!String.Equals(urlNetworkId, networkId, StringComparison.Ordinal))
                {
                    ErrorResponse = $"The URLs of a trust anchor name one roaming network, not '{networkId}' and '{urlNetworkId}'!";
                    return false;
                }

            }

            // The identification trims a text: one with white space around it is none.
            if (!RoamingNetwork_Id.TryParse(networkId!, out RoamingNetworkId) ||
                !String.Equals(RoamingNetworkId.ToString(), networkId, StringComparison.Ordinal))
            {
                ErrorResponse = $"The URL '{URLs[0]}' of a trust anchor is not the one of a roaming network, ~/RNs/{{RN_Id}}, without a query!";
                return false;
            }

            if (ids.Length == 0 ||
                OrderedHolders.Any(keys => keys.Length == 0) ||
                ids.Any(id => id is null || id.Length != 64 || id.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0) ||
                ids.Distinct().Count() != ids.Length)
            {
                ErrorResponse = "A trust anchor names at least one identity key by its @id, 64 lowercase hexadecimal digits, each once, and every holder with at least one!";
                return false;
            }

            if (MinConsensus < 1 || MinConsensus > OrderedHolders.Length)
            {
                ErrorResponse = $"The minConsensus {MinConsensus} of a trust anchor needs identity keys of as many holders, not of {OrderedHolders.Length}!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        /// <summary>
        /// Whose URLs a refusal is about.
        /// </summary>
        private const String OfATrustAnchor = "of a trust anchor";

        #region (private static) TryReadURL(Text, NoURL, out URL, out ErrorResponse)

        /// <summary>
        /// Try to read the given URL as written: the URL type trims it and takes a text without a scheme for one of https.
        /// </summary>
        private static Boolean TryReadURL(String?                           Text,
                                          String                            NoURL,
                                          out URL                           URL,
                                          [NotNullWhen(false)] out String?  ErrorResponse)
        {

            URL            = default;
            ErrorResponse  = NoURL;

            if (Text is null || !Text.Contains("://", StringComparison.Ordinal))
                return false;

            if (!POINetworkURLs.IsWellWritten(Text, OfATrustAnchor, out ErrorResponse))
                return false;

            if (URL.TryParse(Text, out URL))
                return true;

            ErrorResponse  = NoURL;
            return false;

        }

        #endregion

        #region (private static) IsHTTP(URL)

        /// <summary>
        /// Whether the given URL is an http or an https URL.
        /// </summary>
        private static Boolean IsHTTP(URL URL)

            => URL.Scheme == URIScheme.https || URL.Scheme == URIScheme.http;

        #endregion


        #region (override) ToString()

        /// <summary>
        /// Return a text representation of this object.
        /// </summary>
        public override String ToString()

            => ToURL();

        #endregion

    }

}

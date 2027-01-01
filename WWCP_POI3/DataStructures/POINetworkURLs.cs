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
using System.Text;
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The URLs of a roaming network, urls (SPECIFICATION.md, section 2): where its copies are served, ~/RNs/{RN_Id} at
    /// every server holding it, e.g. one of each holder of its operator. A property of the roaming network, owned by its
    /// operator, part of its content and so of its ETags and of what its commits sign; the preferred one first, their
    /// order being content. A server serving a copy is not trusted for it: every version is signed. They are for
    /// whoever reads the roaming network to follow, not for a server to follow by itself: https only, without user
    /// information, a query or a fragment, at most MaxCount of them, each at most MaxLength characters.
    /// </summary>
    public static partial class POINetworkURLs
    {

        #region Data

        /// <summary>
        /// The name of the property of a roaming network.
        /// </summary>
        public const String JSONProperty = "urls";

        /// <summary>
        /// The most URLs a roaming network names.
        /// </summary>
        public const Int32  MaxCount      = 16;

        /// <summary>
        /// The most characters of one of them.
        /// </summary>
        public const Int32  MaxLength     = 512;

        #endregion


        #region ToJSON(URLs)

        /// <summary>
        /// The given URLs as a JSON array of their texts, in their order.
        /// </summary>
        public static JArray ToJSON(IEnumerable<URL> URLs)

            => new (URLs.Select(url => url.ToString()));

        #endregion

        #region ToCBOR(URLs)

        /// <summary>
        /// The given URLs as a CBOR array of their texts, in their order.
        /// </summary>
        public static CBORValue ToCBOR(IEnumerable<URL> URLs)

            => CBORValue.FromArray(URLs.Select(url => CBORValue.FromText(url.ToString())));

        #endregion

        #region TryParse(JSON, RoamingNetworkId, out URLs, out ErrorResponse)

        /// <summary>
        /// Try to parse the given URLs of the given roaming network: absent (null), or an array of at least one and at
        /// most MaxCount absolute https URLs of this roaming network, ~/RNs/{RN_Id}, each at most MaxLength characters,
        /// without user information, a query, a fragment or a trailing slash, none twice.
        /// </summary>
        /// <param name="JSON">The JSON value, or null when the property is absent.</param>
        /// <param name="RoamingNetworkId">The roaming network naming them.</param>
        /// <param name="URLs">The URLs, none when absent.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(JToken?                           JSON,
                                       RoamingNetwork_Id                 RoamingNetworkId,
                                       out ImmutableArray<URL>           URLs,
                                       [NotNullWhen(false)] out String?  ErrorResponse)
        {

            URLs = [];

            if (JSON is null)
            {
                ErrorResponse = null;
                return true;
            }

            if (JSON is not JArray array)
            {
                ErrorResponse = $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must be a JSON array of URLs!";
                return false;
            }

            if (array.Count == 0)
            {
                ErrorResponse = $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must name at least one URL, or be left out!";
                return false;
            }

            if (array.Count > MaxCount)
            {
                ErrorResponse = $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must name at most {MaxCount} URLs, not {array.Count}!";
                return false;
            }

            var urls = ImmutableArray.CreateBuilder<URL>(array.Count);

            foreach (var item in array)
            {

                if (item.Type != JTokenType.String || !URL.TryParse(item.Value<String>()!, out var url))
                {
                    ErrorResponse = $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must name absolute URLs, not '{item}'!";
                    return false;
                }

                urls.Add(url);

            }

            if (Invalid(urls, RoamingNetworkId) is String error)
            {
                ErrorResponse = error;
                return false;
            }

            URLs           = urls.ToImmutable();
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region (internal) Invalid(URLs, RoamingNetworkId)

        /// <summary>
        /// Why the given URLs of the given roaming network are invalid, or null: at most MaxCount, each an https URL of
        /// this roaming network, ~/RNs/{RN_Id}, at most MaxLength characters, without user information, a query, a
        /// fragment or a trailing slash, none twice, each written as a trust anchor takes it.
        /// </summary>
        internal static String? Invalid(IReadOnlyCollection<URL>  URLs,
                                        RoamingNetwork_Id         RoamingNetworkId)
        {

            if (URLs.Count > MaxCount)
                return $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must name at most {MaxCount} URLs, not {URLs.Count}!";

            if (URLs.Select(url => url.ToString()).Distinct(StringComparer.Ordinal).Count() != URLs.Count)
                return $"The '{JSONProperty}' of the roaming network '{RoamingNetworkId}' must not name a URL twice!";

            foreach (var url in URLs)
            {

                var text      = url.ToString();

                if (text.Length > MaxLength)
                    return $"A URL of the roaming network '{RoamingNetworkId}' has {text.Length} characters, more than {MaxLength}!";

                // Followed by whoever reads the roaming network: over TLS only, as the documents read there are checked
                // by their signatures, but who asks for them, and for what, is nobody else's.
                if (url.Scheme != URIScheme.https)
                    return $"The URL '{url}' of the roaming network '{RoamingNetworkId}' is no https URL!";

                // No user information: what a version names, everybody reads.
                var authority = text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..];
                authority     = authority[..(authority.IndexOf('/') is >= 0 and var slash ? slash : authority.Length)];

                if (authority.Contains('@'))
                    return $"The URL '{url}' of the roaming network '{RoamingNetworkId}' must not name user information!";

                // The trust anchor of the roaming network names them (section 8.6).
                if (!IsWellWritten(text, $"of the roaming network '{RoamingNetworkId}'", out var error))
                    return error;

                var path      = url.Path.ToString();
                var segments  = path.Split('/');

                if (url.QueryString is not null || url.Fragment is not null || path.EndsWith('/') ||
                    segments.Length < 2 || segments[^2] != "RNs" ||
                    Unescape(segments[^1]) is not { Length: > 0 } urlNetworkId)
                {
                    return $"The URL '{url}' of the roaming network '{RoamingNetworkId}' is not the one of a roaming network, ~/RNs/{{RN_Id}}, without a query, a fragment or a trailing slash!";
                }

                if (!String.Equals(urlNetworkId, RoamingNetworkId.ToString(), StringComparison.Ordinal))
                    return $"The URL '{url}' of the roaming network '{RoamingNetworkId}' is one of the roaming network '{urlNetworkId}'!";

            }

            return null;

        }

        #endregion

        #region (internal) IsWellWritten(URL, Of, out ErrorResponse)

        /// <summary>
        /// Whether the given absolute URL is written as every verifier reads it (SPECIFICATION.md, sections 2 and 8.6):
        /// without white space, control characters and "\", without user information, its host in ASCII and not
        /// percent-encoded, an internationalized one in Punycode, "xn--…", an IPv4 address where its last label is a
        /// number, and its port, if any, one from 1 to 65535. So everybody asks the same host, without a mapping of its own
        /// from the texts that look like it, and nobody takes the user of "https://hub.example@evil.example/…" for it.
        /// </summary>
        /// <param name="URL">An absolute URL.</param>
        /// <param name="Of">Whose URL it is, for the error response.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        internal static Boolean IsWellWritten(String                            URL,
                                              String                            Of,
                                              [NotNullWhen(false)] out String?  ErrorResponse)
        {

            // White space of Unicode, and U+FEFF, which JavaScript counts to it.
            if (URL.Any(character => Char.IsWhiteSpace(character) || Char.IsControl(character) || character is '\uFEFF' or '\\'))
            {
                ErrorResponse = $"The URL '{URL}' {Of} must not contain white space, control characters or a backslash!";
                return false;
            }

            var authority  = URL[(URL.IndexOf("://", StringComparison.Ordinal) + 3)..];
            var end        = authority.AsSpan().IndexOfAny('/', '?', '#');

            if (end >= 0)
                authority  = authority[..end];

            if (authority.Contains('@'))
            {
                ErrorResponse = $"The URL '{URL}' {Of} must not name user information!";
                return false;
            }

            if (!authority.All(Char.IsAscii) || (authority.Contains('%') && !authority.StartsWith('[')))
            {
                ErrorResponse = $"The host of the URL '{URL}' {Of} must be written in ASCII, an internationalized one in Punycode, 'xn--…'!";
                return false;
            }

            // The first ":" behind an IPv6 address in brackets, or else the first one. The zone of such an address, "%25…",
            // is one of this machine alone.
            var portAt     = authority.IndexOf(':', Math.Max(0, authority.LastIndexOf(']')));
            var host       = portAt < 0 ? authority : authority[..portAt];

            if (authority.Contains('%') ||
                !URLHost.TryParse(host, out _) ||
                (EndsInANumber().IsMatch(host) && !IPv4Address().IsMatch(host)) ||
                (host.StartsWith('[') && host.Contains('.') && !EndsInAnIPv4Address().IsMatch(host)) ||
                (portAt >= 0 && !Port().IsMatch(authority.AsSpan(portAt + 1))) ||
                (portAt >= 0 && Int32.Parse(authority.AsSpan(portAt + 1), CultureInfo.InvariantCulture) > 65535))
            {
                ErrorResponse = $"The URL '{URL}' {Of} must name a valid host and, if any, a port from 1 to 65535!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        /// <summary>
        /// A port in decimal digits, not zero and without zeros in front of it.
        /// </summary>
        [GeneratedRegex("^[1-9][0-9]{0,4}\\z")]
        private static partial Regex Port();

        /// <summary>
        /// A host whose last label, a dot at its end left out, is a number, decimal or hexadecimal after "0x", also "0x" alone,
        /// which the WHATWG URL standard reads as 0. Such a host is an IPv4 address or none: some read 192.0.2.010 as
        /// 192.0.2.8, and others look it up as a name.
        /// </summary>
        [GeneratedRegex("(?:^|\\.)(?:[0-9]+|0[xX][0-9a-fA-F]*)\\.?\\z")]
        private static partial Regex EndsInANumber();

        /// <summary>
        /// Four decimal numbers from 0 to 255 without zeros in front of them, with or without a dot at the end.
        /// </summary>
        [GeneratedRegex("^(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\\.?\\z")]
        private static partial Regex IPv4Address();

        /// <summary>
        /// An IPv6 address in brackets ending in an IPv4 address, e.g. [::ffff:192.0.2.1]: without zeros in front of its numbers,
        /// and no other one before it, which .NET takes and the WHATWG URL standard does not.
        /// </summary>
        [GeneratedRegex("^\\[[0-9a-fA-F:]*:(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\\]\\z")]
        private static partial Regex EndsInAnIPv4Address();

        #endregion

        #region (internal) Unescape(Text)

        private static readonly UTF8Encoding StrictUTF8 = new (false, true);

        /// <summary>
        /// The given text without its percent-encoding, or null where an escape of it is broken or no UTF-8:
        /// Uri.UnescapeDataString leaves such a one as it is.
        /// </summary>
        internal static String? Unescape(String Text)
        {

            if (!Text.Contains('%'))
                return Text;

            using var bytes = new MemoryStream(Text.Length);

            try
            {

                for (var i = 0; i < Text.Length; i++)
                {

                    if (Text[i] != '%')
                    {

                        // Up to the next escape: a character may be two of UTF-16.
                        var next = Text.IndexOf('%', i);
                        var part = next < 0 ? Text[i..] : Text[i..next];

                        bytes.Write(StrictUTF8.GetBytes(part));
                        i += part.Length - 1;

                    }

                    else if (i + 2 < Text.Length && Char.IsAsciiHexDigit(Text[i + 1]) && Char.IsAsciiHexDigit(Text[i + 2]))
                    {
                        bytes.WriteByte(Convert.ToByte(Text.Substring(i + 1, 2), 16));
                        i += 2;
                    }

                    else
                        return null;

                }

                return StrictUTF8.GetString(bytes.ToArray());

            }
            catch (ArgumentException)
            {
                return null;
            }

        }

        #endregion

    }

}

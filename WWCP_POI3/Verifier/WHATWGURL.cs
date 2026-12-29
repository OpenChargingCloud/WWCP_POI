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

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The normal form of http and https URLs before they are compared or hashed (SPECIFICATION.md, section 13.3): as the
    /// WHATWG URL standard serializes them, "URL.href" of WWCP_POI.TS. System.Uri writes others: it decodes "%7E", writes
    /// "%c3" in upper case, encodes "|", and leaves an internationalized host as it is.
    /// </summary>
    public static class WHATWGURL
    {

        #region Data

        // Without AllowUnassigned, and with "_" in host names (UTS #46, UseSTD3ASCIIRules=false), nontransitional. It does not
        // check the rules of RFC 5893 for labels written from right to left (CheckBidi), as the standard does: a host breaking
        // them, which no registry gives, is taken here.
        private static readonly IdnMapping IDNA = new() { AllowUnassigned = false, UseStd3AsciiRules = false };

        // What the percent-encode sets of the standard have besides the control characters and everything beyond "~".
        private const String FragmentSet  = " \"<>`";
        private const String QuerySet     = " \"#<>'";
        private const String PathSet      = " \"#<>?^`{}";
        private const String UserInfoSet  = PathSet + "/:;=@[\\]|";

        // The forbidden domain code points of the standard besides the control characters.
        private const String ForbiddenInHosts = " #/:<>?@[\\]^|%\u007f";

        #endregion


        #region TryNormalize(Text, out URL, out Host)

        /// <summary>
        /// Try to normalize the given absolute http or https URL. The standard repairs what is no URL as written: a text
        /// without "//" after the scheme, with a backslash, or with a percent-encoded host is refused here instead.
        /// </summary>
        /// <param name="Text">The URL as written.</param>
        /// <param name="URL">The normalized URL.</param>
        /// <param name="Host">Its host: in lower case and Punycode, an IPv4 address as four decimal numbers, an IPv6 address in brackets.</param>
        public static Boolean TryNormalize([NotNullWhen(true)]  String?      Text,
                                           [NotNullWhen(true)]  out String?  URL,
                                           [NotNullWhen(true)]  out String?  Host)
        {

            URL   = null;
            Host  = null;

            if (Text is null || Text.Contains('\\'))
                return false;

            // The standard leaves out control characters and spaces at the edges, and tabs and line breaks everywhere.
            var text       = Text.Trim(ControlsAndSpace).Replace("\t", "").Replace("\n", "").Replace("\r", "");

            var scheme     = text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https"
                           : text.StartsWith("http://",  StringComparison.OrdinalIgnoreCase) ? "http"
                           : null;

            if (scheme is null)
                return false;

            var rest       = text[(scheme.Length + 3)..];
            var end        = rest.AsSpan().IndexOfAny('/', '?', '#');
            var authority  = end < 0 ? rest : rest[..end];
            rest           = end < 0 ? ""   : rest[end..];

            // The credentials end at the last "@".
            var at         = authority.LastIndexOf('@');
            var userInfo   = at < 0 ? "" : authority[..at];
            var hostPort   = authority[(at + 1)..];

            var portAt     = hostPort.IndexOf(':', Math.Max(0, hostPort.LastIndexOf(']')));
            var port       = portAt < 0 ? "" : hostPort[(portAt + 1)..];

            if (!TryNormalizeHost(portAt < 0 ? hostPort : hostPort[..portAt], out var host) ||
                !TryNormalizePort(port, scheme == "https" ? 443 : 80, out var normalizedPort))
            {
                return false;
            }

            var fragmentAt = rest.IndexOf('#');
            var fragment   = fragmentAt < 0 ? null : rest[(fragmentAt + 1)..];
            rest           = fragmentAt < 0 ? rest : rest[..fragmentAt];

            var queryAt    = rest.IndexOf('?');
            var query      = queryAt    < 0 ? null : rest[(queryAt + 1)..];
            rest           = queryAt    < 0 ? rest : rest[..queryAt];

            var url        = new StringBuilder(scheme).Append("://");

            if (userInfo.TrimStart(':').Length > 0)
            {
                var passwordAt = userInfo.IndexOf(':');
                url.Append(Encode(passwordAt < 0 ? userInfo : userInfo[..passwordAt], UserInfoSet));
                if (passwordAt >= 0 && passwordAt + 1 < userInfo.Length)
                    url.Append(':').Append(Encode(userInfo[(passwordAt + 1)..], UserInfoSet));
                url.Append('@');
            }

            url.Append(host).Append(normalizedPort).Append(NormalizePath(rest));

            if (query    is not null)
                url.Append('?').Append(Encode(query,    QuerySet));

            if (fragment is not null)
                url.Append('#').Append(Encode(fragment, FragmentSet));

            URL   = url.ToString();
            Host  = host;
            return true;

        }

        #endregion

        #region (internal) ForHashing(URL)

        /// <summary>
        /// The given URL normalized and without "/" at its end, as it is hashed (SPECIFICATION.md, sections 13.3 and 13.4);
        /// one that can not be normalized as it is written.
        /// </summary>
        /// <param name="URL">A URL.</param>
        internal static String ForHashing(String URL)

            => (TryNormalize(URL, out var normalized, out _)
                    ? normalized
                    : URL).TrimEnd('/');

        #endregion


        #region (private) ControlsAndSpace

        private static readonly Char[] ControlsAndSpace = [ .. Enumerable.Range(0, 0x21).Select(character => (Char) character) ];

        #endregion

        #region (private) Encode(Text, Set)

        /// <summary>
        /// Percent-encode the given text in UTF-8: control characters, everything beyond "~" and the characters of the given
        /// set; what is percent-encoded already stays as it is written.
        /// </summary>
        private static String Encode(String Text, String Set)
        {

            var encoded = new StringBuilder(Text.Length);
            Span<Byte> utf8 = stackalloc Byte[4];

            // A surrogate alone is U+FFFD.
            foreach (var rune in Text.EnumerateRunes())
            {
                if (rune.Value is >= 0x20 and <= 0x7e && !Set.Contains((Char) rune.Value))
                    encoded.Append((Char) rune.Value);
                else
                    foreach (var value in utf8[..rune.EncodeToUtf8(utf8)])
                        encoded.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }

            return encoded.ToString();

        }

        #endregion

        #region (private) NormalizePath(Path)

        /// <summary>
        /// Resolve the segments "." and "..", also percent-encoded ones, and percent-encode the others; "/", when empty.
        /// </summary>
        private static String NormalizePath(String Path)
        {

            var segments  = Path.Length == 0 ? [ "" ] : Path[1..].Split('/');
            var path      = new List<String>(segments.Length);

            for (var i = 0; i < segments.Length; i++)
            {

                var dots  = segments[i].Replace("%2e", ".", StringComparison.OrdinalIgnoreCase);
                var last  = i == segments.Length - 1;

                if (dots == ".." && path.Count > 0)
                    path.RemoveAt(path.Count - 1);

                if (dots is "." or "..")
                {
                    if (last)
                        path.Add("");
                }
                else
                    path.Add(Encode(segments[i], PathSet));

            }

            return "/" + String.Join('/', path);

        }

        #endregion

        #region (private) TryNormalizePort(Port, DefaultPort, out Normalized)

        private static Boolean TryNormalizePort(String Port, Int32 DefaultPort, out String Normalized)
        {

            Normalized = "";

            if (Port.Length == 0)
                return true;

            if (!Port.All(Char.IsAsciiDigit) || !UInt16.TryParse(Port.TrimStart('0').PadLeft(1, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                return false;

            if (port != DefaultPort)
                Normalized = ":" + port.ToString(CultureInfo.InvariantCulture);

            return true;

        }

        #endregion

        #region (private) TryNormalizeHost(Text, out Host)

        private static Boolean TryNormalizeHost(String                            Text,
                                                [NotNullWhen(true)] out String?  Host)
        {

            Host = null;

            if (Text.StartsWith('['))
            {

                if (!Text.EndsWith(']') || Text.Contains('%') ||
                    !IPAddress.TryParse(Text[1..^1], out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
                {
                    return false;
                }

                Host = "[" + SerializeIPv6(address) + "]";
                return true;

            }

            String host;

            try
            {
                host = (Text.All(Char.IsAscii) ? Text : IDNA.GetAscii(Text)).ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                return false;
            }

            if (host.Length == 0 || host.Any(character => character < ' ' || ForbiddenInHosts.Contains(character)))
                return false;

            // A host whose last label is a number is an IPv4 address or nothing.
            var labels = host.Split('.').ToList();

            if (labels.Count > 1 && labels[^1].Length == 0)
                labels.RemoveAt(labels.Count - 1);

            if ((labels[^1].Length > 0 && labels[^1].All(Char.IsAsciiDigit)) || TryParseIPv4Number(labels[^1], out _))
                return TryParseIPv4(labels, out Host);

            Host = host;
            return true;

        }

        #endregion

        #region (private) TryParseIPv4(Labels, out Address) / TryParseIPv4Number(Text, out Number)

        /// <summary>
        /// One to four numbers, decimal, octal after "0" or hexadecimal after "0x", the last one filling the bytes left.
        /// </summary>
        private static Boolean TryParseIPv4(IReadOnlyList<String>             Labels,
                                            [NotNullWhen(true)] out String?  Address)
        {

            Address = null;

            if (Labels.Count > 4)
                return false;

            var address = BigInteger.Zero;

            for (var i = 0; i < Labels.Count; i++)
            {

                var last = i == Labels.Count - 1;

                if (!TryParseIPv4Number(Labels[i], out var number) ||
                    number >= (last ? BigInteger.Pow(256, 4 - i) : 256))
                {
                    return false;
                }

                address += last ? number : number * BigInteger.Pow(256, 3 - i);

            }

            var value = (UInt32) address;

            Address = $"{value >> 24}.{(value >> 16) & 0xff}.{(value >> 8) & 0xff}.{value & 0xff}";
            return true;

        }

        private static Boolean TryParseIPv4Number(String Text, out BigInteger Number)
        {

            Number = BigInteger.Zero;

            if (Text.Length == 0)
                return false;

            var radix  = Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : Text.Length > 1 && Text[0] == '0' ? 8 : 10;
            var digits = radix == 16 ? Text[2..] : Text;

            if (!digits.All(digit => Char.IsAsciiHexDigit(digit) && Convert.ToInt32(digit.ToString(), 16) < radix))
                return false;

            // More digits than any address has, however many zeros: what is left of them decides.
            digits = digits.TrimStart('0');

            if (digits.Length > 16)
                Number = BigInteger.Pow(256, 4);
            else
                foreach (var digit in digits)
                    Number = Number * radix + Convert.ToInt32(digit.ToString(), 16);

            return true;

        }

        #endregion

        #region (private) SerializeIPv6(Address)

        /// <summary>
        /// Eight hexadecimal numbers without leading zeros, the first longest run of two zeros or more as "::"; never an
        /// embedded IPv4 address, which System.Net.IPAddress writes.
        /// </summary>
        private static String SerializeIPv6(IPAddress Address)
        {

            var bytes   = Address.GetAddressBytes();
            var pieces  = Enumerable.Range(0, 8).Select(i => (bytes[2*i] << 8) | bytes[2*i + 1]).ToArray();
            var start   = -1;
            var length  = 1;

            for (var i = 0; i < 8; i++)
            {
                var run = pieces.Skip(i).TakeWhile(piece => piece == 0).Count();
                if (run > length)
                    (start, length) = (i, run);
            }

            static String Join(IEnumerable<Int32> Pieces)
                => String.Join(':', Pieces.Select(piece => piece.ToString("x", CultureInfo.InvariantCulture)));

            return start < 0
                       ? Join(pieces)
                       : Join(pieces.Take(start)) + "::" + Join(pieces.Skip(start + length));

        }

        #endregion

    }

}

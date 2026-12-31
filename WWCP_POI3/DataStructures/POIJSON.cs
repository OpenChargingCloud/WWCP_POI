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
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Hermod.Mail;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Parses the values of a text, e.g. an identification.
    /// </summary>
    internal delegate Boolean POITextParser<T>(String Text, out T Value);

    /// <summary>
    /// Parses an embedded JSON object, e.g. a charging station of a charging pool.
    /// </summary>
    internal delegate Boolean POIObjectParser<T>(JObject JSON, [NotNullWhen(true)] out T? Value, [NotNullWhen(false)] out String? ErrorResponse);


    /// <summary>
    /// Reading JSON text as section 1 of the specification asks whoever reads JSON to hash or verify it again, and
    /// helpers for the JSON representations of the POI3 entities.
    /// </summary>
    /// <remarks>
    /// Public is the reading alone: Read(), and Reader() with ReadFrom() for a reader that goes on after the first value.
    /// A client verifying what it was given itself, a roaming network, a commit, a proof, reads its text with them, or
    /// with the TryParse(Text, …) of what it reads, which read with them; read so, the JSON is hashed again as it was
    /// written, with CanonicalJSON. The helpers of the entities are internal.
    /// </remarks>
    public static partial class POIJSON
    {

        #region (static) class PropertyKeys

        /// <summary>
        /// Property keys for JSON and CBOR (de-)serialization the helpers read by default.
        /// </summary>
        internal static class PropertyKeys
        {

            /// <summary>
            /// The property of its address.
            /// </summary>
            public const String  Address       = "address";

            /// <summary>
            /// The property of its geographical location.
            /// </summary>
            public const String  GeoLocation   = "geoLocation";

        }

        #endregion

        #region (static) class ContactKeys

        /// <summary>
        /// The property keys of the contact data of an organization, as TryParseContact(…) reads them.
        /// </summary>
        internal static class ContactKeys
        {

            /// <summary>
            /// The property of its logos: at most one.
            /// </summary>
            public const String  Logos                = "logos";

            /// <summary>
            /// The property of the URI of its logo.
            /// </summary>
            public const String  LogoURI              = "uri";

            /// <summary>
            /// The property of its address.
            /// </summary>
            public const String  Address              = "address";

            /// <summary>
            /// The property of its geographical location.
            /// </summary>
            public const String  GeoLocation          = "geoLocation";

            /// <summary>
            /// The property of its telephone number.
            /// </summary>
            public const String  Telephone            = "telephone";

            /// <summary>
            /// The property of its e-mail address.
            /// </summary>
            public const String  EMailAddress         = "eMailAddress";

            /// <summary>
            /// The property of its homepage.
            /// </summary>
            public const String  Homepage             = "homepage";

            /// <summary>
            /// The property of its hotline phone number.
            /// </summary>
            public const String  HotlinePhoneNumber   = "hotline";

            /// <summary>
            /// The property of the URL of its terms and conditions.
            /// </summary>
            public const String  TermsAndConditions   = "termsAndConditions";

            /// <summary>
            /// The property of its data licenses, given completely.
            /// </summary>
            public const String  DataLicenses         = "dataLicenses";

            /// <summary>
            /// The property of the identifications of its data licenses.
            /// </summary>
            public const String  DataLicenseIds       = "dataLicenseIds";

        }

        #endregion

        #region ToText              (JSON)

        /// <summary>
        /// The JSON text of the given JSON, every number as it is: for a store, a response and a WebSocket message,
        /// whatever is read again.
        /// </summary>
        /// <remarks>
        /// Decimals are read as decimals, keeping their decimal places, and the canonical JSON and CBOR the ETags and
        /// signatures are calculated over keep them as well. Newtonsoft writes a decimal without decimal places with
        /// one, 150000 as 150000.0, which reads back as another decimal: a roaming network read again would not have
        /// the ETags it was written with. Written so, the text is canonical JSON, with its properties ordinally sorted.
        /// </remarks>
        internal static String ToText(JToken JSON)

            => CanonicalJSON.Serialize(JSON);

        #endregion

        #region Write               (Stream, JSON)

        /// <summary>
        /// Write the JSON text of the given JSON to the given stream as UTF-8, the bytes of ToText(), without making it a
        /// string first: also a JSON longer than a string may be, e.g. the snapshot of a large roaming network in a store.
        /// The stream is flushed, not closed.
        /// </summary>
        /// <param name="Stream">A stream to write to.</param>
        /// <param name="JSON">The JSON.</param>
        internal static void Write(Stream  Stream,
                                   JToken  JSON)

            => CanonicalJSON.Write(Stream, JSON);

        #endregion

        #region DefaultMaxDepth

        /// <summary>
        /// The maximum depth of a value of the JSON read, as of WWCP_POI.TS (MAX_DEPTH of src/json/parse.ts).
        /// </summary>
        public const Int32 DefaultMaxDepth = 256;

        /// <summary>
        /// The MaxDepth of Newtonsoft for the given maximum depth of a value: it counts the objects and arrays a value is
        /// in, as of the value of an object of the maximum depth.
        /// </summary>
        private static Int32 NewtonsoftDepth(Int32 MaxDepth)
            => MaxDepth + 1;

        #endregion

        #region Read                (Text, MaxDepth = 256)

        /// <summary>
        /// JSON text read as it was written, for whatever is hashed or signed again (section 1 of the specification):
        /// strings stay strings, also those that look like a point in time, numbers with a fraction or an exponent are
        /// decimals, as written, and an object names each of its properties once.
        /// </summary>
        /// <remarks>
        /// A number a decimal cannot hold as written is refused, not rounded: one with more than 28 decimal places, as
        /// 1e-30, or with a mantissa above 96 bits, as 7922816251426433759354395033.6 or 1e30, in the words of
        /// WWCP_POI.TS. Read as decimals they were 0 and 7922816251426433759354395034, and a change set with such a value
        /// was taken with a content its sender had not signed; Newtonsoft refused 1e30 in words of its own. Of a property
        /// named twice the last one was taken, where other readers take the first: it is refused, in the words of
        /// WWCP_POI.TS. What RFC 8259 does not call JSON is refused as well, which Newtonsoft takes: a trailing comma, a
        /// comment, single quotes, a name without quotes, 01 and 0x10, a raw control character in a string, and a second
        /// value after the first, which it dropped. A change set so written was taken here and refused by every reader of
        /// JSON. Each is refused as WWCP_POI.TS refuses it, in its words, at its position: "Invalid JSON at position 3:
        /// unexpected ']'!" of [1,], in UTF-16 code units; also a value nested deeper than MaxDepth, a value of an object
        /// or array of that depth. And each value is the one WWCP_POI.TS reads: Newtonsoft, which read the text before,
        /// rounded a number of more than 29 digits, e.g. 0.025079898646343627805525684883E+13, read 0e-28 as 0 and
        /// refused 0e30. An unpaired surrogate of a string is read as U+FFFD, as canonical JSON writes it.
        /// JObject.Parse() takes most of it, makes a double of 1.50 and a date of a string that looks like one: whatever
        /// is signed or hashed again is read here, e.g. a file a client verifies itself.
        /// </remarks>
        /// <param name="Text">The JSON text.</param>
        /// <param name="MaxDepth">The maximum depth of a value, as WWCP_POI.TS counts it: 0 of the JSON, 1 of its values, and so on.</param>
        /// <exception cref="JsonReaderException">When the text is no JSON, or no JSON so read.</exception>
        public static JToken Read(String  Text,
                                  Int32   MaxDepth   = DefaultMaxDepth)

            => Parse(Text, MaxDepth, Alone: true);

        #endregion

        #region UTF8Text            (UTF8)

        /// <summary>
        /// Why a JSON document of bytes that are no valid UTF-8 is refused.
        /// </summary>
        public const String InvalidUTF8 = "Invalid UTF-8 in JSON document!";

        private static readonly UTF8Encoding strictUTF8 = new (encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        /// <summary>
        /// The text of the given UTF-8 bytes of a JSON document, e.g. of a request body (SPECIFICATION.md, section 1):
        /// bytes that are no valid UTF-8 are refused, not read as U+FFFD, so that no two documents read as one text.
        /// </summary>
        /// <param name="UTF8">The UTF-8 bytes of a JSON document.</param>
        /// <exception cref="FormatException">When the bytes are no valid UTF-8.</exception>
        public static String UTF8Text(ReadOnlySpan<Byte> UTF8)
        {
            try
            {
                return strictUTF8.GetString(UTF8);
            }
            catch (DecoderFallbackException e)
            {
                throw new FormatException(InvalidUTF8, e);
            }
        }

        #endregion

        #region TryUTF8Text         (UTF8, out Text, out ErrorResponse)

        /// <summary>
        /// The text of the given UTF-8 bytes of a JSON document, as UTF8Text gives it, or InvalidUTF8.
        /// </summary>
        /// <param name="UTF8">The UTF-8 bytes of a JSON document.</param>
        /// <param name="Text">The text.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryUTF8Text(ReadOnlySpan<Byte>                UTF8,
                                          [NotNullWhen(true)]  out String?  Text,
                                          [NotNullWhen(false)] out String?  ErrorResponse)
        {
            try
            {
                Text           = strictUTF8.GetString(UTF8);
                ErrorResponse  = null;
                return true;
            }
            catch (DecoderFallbackException)
            {
                Text           = null;
                ErrorResponse  = InvalidUTF8;
                return false;
            }
        }

        #endregion

        #region Read                (Stream, MaxDepth = 256)

        /// <summary>
        /// The JSON value of the given stream of UTF-8, read as Read(Text) reads it, without making it a string first:
        /// also a JSON longer than a string may be, e.g. the snapshot of a large roaming network in a store. The stream is
        /// read once, to its end, and not closed.
        /// </summary>
        /// <param name="Stream">A stream of UTF-8 JSON.</param>
        /// <param name="MaxDepth">The maximum depth of a value of the JSON, as Read(Text) counts it.</param>
        /// <exception cref="JsonReaderException">When the stream holds no JSON, or no JSON so read; a byte order mark is no JSON.</exception>
        public static JToken Read(Stream  Stream,
                                  Int32   MaxDepth   = DefaultMaxDepth)

            => Parse(Stream, MaxDepth);

        #endregion

        #region Reader              (Text, MaxDepth = 256)

        /// <summary>
        /// A reader of the given JSON text, as Read() reads it: dates stay text, numbers with a fraction decimals.
        /// </summary>
        /// <remarks>
        /// Its first value is read with ReadFrom(), which refuses what Read() refuses; read with JToken.ReadFrom() it
        /// may name a property twice, have a number a decimal cannot hold, or be no JSON as RFC 8259 writes it.
        /// </remarks>
        /// <param name="Text">The JSON text.</param>
        /// <param name="MaxDepth">The maximum depth of a value of the JSON, as Read(Text) counts it.</param>
        public static JsonTextReader Reader(String  Text,
                                            Int32   MaxDepth   = DefaultMaxDepth)

            => new (new StringReader(Text)) {
                   DateParseHandling   = DateParseHandling.None,
                   FloatParseHandling  = FloatParseHandling.Decimal,
                   MaxDepth            = NewtonsoftDepth(MaxDepth)
               };

        #endregion

        #region ReadFrom            (Reader, Text)

        /// <summary>
        /// The first JSON value of the given reader of the given JSON text, as Read() reads it, for a reader that goes on
        /// after it, e.g. to find out whether there is more.
        /// </summary>
        /// <remarks>
        /// What follows the first value is not checked: whether there is more, Reader.Read() tells, false at the end of
        /// the text, a JsonReaderException before a second value; what to answer to it is the caller's, e.g. to a
        /// WebSocket message that must be one JSON array. A reader already past the start of the text is not one
        /// ReadFrom() reads: the text is read from its first value on, as Read() reads it, and the reader is moved past
        /// that value.
        /// </remarks>
        /// <param name="Reader">A reader of the JSON text, from Reader().</param>
        /// <param name="Text">The JSON text the reader reads.</param>
        /// <exception cref="JsonReaderException">When the text is no JSON, or no JSON so read.</exception>
        public static JToken ReadFrom(JsonTextReader  Reader,
                                      String          Text)
        {

            var json = Parse(Text, Reader.MaxDepth is Int32 depth ? depth - 1 : DefaultMaxDepth, Alone: false);

            // Past the value, for what follows it: its numbers as doubles, which Newtonsoft reads all of the ones read.
            var floats = Reader.FloatParseHandling;

            try
            {
                Reader.FloatParseHandling = FloatParseHandling.Double;
                Reader.Read();
                Reader.Skip();
            }
            finally
            {
                Reader.FloatParseHandling = floats;
            }

            return json;

        }

        #endregion

        #region (private static) Parse(Text, MaxDepth, Alone)

        /// <summary>
        /// The first JSON value of the given text, alone in the text if so asked, as WWCP_POI.TS (src/json/parse.ts)
        /// reads it: JSON as RFC 8259 writes it, each of its objects naming a property once, each number with a fraction or
        /// an exponent the decimal it is written as, else refused, with the same error at the same position, in UTF-16 code
        /// units, where the parser stops, in the document order of its errors.
        /// </summary>
        /// <remarks>
        /// Newtonsoft, which read it before, takes more than JSON, takes the last of a property named twice, rounds a
        /// number of more than 29 digits, refuses 0e30, makes U+FFFD of an escaped unpaired surrogate, and words its
        /// errors in its own way: whatever was signed or hashed again was another value than WWCP_POI.TS read.
        /// </remarks>
        private static JToken Parse(String   Text,
                                    Int32    MaxDepth,
                                    Boolean  Alone)
        {

            ArgumentNullException.ThrowIfNull(Text);

            var parser = new Parser(Text, MaxDepth);

            parser.SkipWhitespace();

            var value = parser.ParseValue(0);

            // What follows the first value is its caller's; but a number or literal must end where Newtonsoft ends it,
            // which the caller reads on with, e.g. not 0 of 0x10.
            if (!Alone)
            {

                if (parser.EndsGlued)
                    throw parser.Fail("more than one JSON value");

                return value;

            }

            parser.SkipWhitespace();

            if (!parser.AtEnd)
                throw parser.Fail("more than one JSON value");

            return value;

        }

        /// <summary>
        /// The same for the JSON value of the given stream of UTF-8, alone in it, read piece by piece. A byte order mark is
        /// no JSON, as of WWCP_POI.TS (parseJSONBytes).
        /// </summary>
        private static JToken Parse(Stream  Stream,
                                    Int32   MaxDepth)
        {

            using var text    = new StreamReader(Stream, new UTF8Encoding(false, throwOnInvalidBytes: true), false, 1 << 16, leaveOpen: true);
            var       parser  = new Parser(text, MaxDepth);

            try
            {

                parser.SkipWhitespace();

                var value = parser.ParseValue(0);

                parser.SkipWhitespace();

                if (!parser.AtEnd)
                    throw parser.Fail("more than one JSON value");

                return value;

            }
            catch (DecoderFallbackException e)
            {
                // As the bytes of a request body (UTF8Text), and in the words of parseJSONBytes() of WWCP_POI.TS.
                throw new JsonReaderException(InvalidUTF8, e);
            }

        }

        /// <summary>
        /// The parser of WWCP_POI.TS, building the JSON as Newtonsoft builds it with FloatParseHandling.Decimal and
        /// DateParseHandling.None: strings as strings, whole numbers as Int64 or, beyond, BigInteger, numbers with a
        /// fraction or an exponent as decimals, with as many decimal places as WWCP_POI.TS gives them.
        /// </summary>
        private sealed class Parser
        {

            private readonly TextReader?            more;
            private          Char[]                 buffer;
            private          ReadOnlyMemory<Char>   window;
            private          Int32                  at;
            private          Int64                  before;
            private readonly Int32                  maxDepth;
            private readonly List<HashSet<String>>  names   = [];
            private readonly StringBuilder          builder = new();
            private          Boolean                scalar;

            public Parser(String  Text,
                          Int32   MaxDepth)
            {
                this.buffer    = [];
                this.window    = Text.AsMemory();
                this.maxDepth  = MaxDepth;
            }

            public Parser(TextReader  Text,
                          Int32       MaxDepth)
            {
                this.more      = Text;
                this.buffer    = new Char[1 << 16];
                this.window    = ReadOnlyMemory<Char>.Empty;
                this.maxDepth  = MaxDepth;
            }

            /// <summary>
            /// The position the parser is at, in UTF-16 code units from the start of the text.
            /// </summary>
            private Int64 Position
                => before + at;

            public Boolean AtEnd
                => Peek() < 0;

            /// <summary>
            /// Whether the first value is a number or a literal, followed by more than whitespace without whitespace
            /// between them.
            /// </summary>
            public Boolean EndsGlued
                => scalar && Peek() is >= 0 and not (' ' or '\t' or '\n' or '\r');

            public JsonReaderException Fail(String What)
                => new ($"Invalid JSON at position {Position}: {What}!");

            /// <summary>
            /// The character the given number of characters ahead, or -1 behind the end of the text.
            /// </summary>
            private Int32 Peek(Int32 Ahead = 0)
            {

                if (at + Ahead < window.Length)
                    return window.Span[at + Ahead];

                return Filled(Ahead + 1)
                           ? window.Span[at + Ahead]
                           : -1;

            }

            /// <summary>
            /// Whether the window holds the given number of characters from the position on, after reading more of the
            /// text into it, if there is more.
            /// </summary>
            private Boolean Filled(Int32 Needed)
            {

                if (more is null)
                    return false;

                var length = window.Length - at;

                if (at > 0)
                {
                    Array.Copy(buffer, at, buffer, 0, length);
                    before += at;
                    at      = 0;
                }

                if (Needed > buffer.Length)
                    Array.Resize(ref buffer, Math.Max(Needed, buffer.Length * 2));

                while (length < Needed)
                {

                    var read = more.Read(buffer, length, buffer.Length - length);

                    if (read == 0)
                        break;

                    length += read;

                }

                window = buffer.AsMemory(0, length);

                return length >= Needed;

            }

            public void SkipWhitespace()
            {
                while (true)
                {

                    var span = window.Span;

                    while (at < span.Length)
                    {
                        var c = span[at];
                        if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
                            at++;
                        else
                            return;
                    }

                    if (!Filled(1))
                        return;

                }
            }

            public JToken ParseValue(Int32 Depth)
            {

                if (Depth > maxDepth)
                    throw Fail($"nested deeper than {maxDepth}");

                var c = Peek();

                switch (c)
                {

                    case '{':  return ParseObject(Depth);
                    case '[':  return ParseArray (Depth);
                    case '"':  return new JValue(ParseString());
                    case 't':  ParseLiteral("true");   scalar = Depth == 0;  return new JValue(true);
                    case 'f':  ParseLiteral("false");  scalar = Depth == 0;  return new JValue(false);
                    case 'n':  ParseLiteral("null");   scalar = Depth == 0;  return JValue.CreateNull();

                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            var number = ParseNumber();
                            scalar = Depth == 0;
                            return number;
                        }
                        throw Fail(c < 0 ? "unexpected end" : $"unexpected '{(Char) c}'");

                }

            }

            private void ParseLiteral(String Word)
            {

                for (var i = 0; i < Word.Length; i++)
                    if (Peek(i) != Word[i])
                        throw Fail($"expected '{Word}'");

                at += Word.Length;

            }

            private JObject ParseObject(Int32 Depth)
            {

                var json = new JObject();

                while (names.Count <= Depth)
                    names.Add(new HashSet<String>(StringComparer.Ordinal));

                var named = names[Depth];
                named.Clear();

                at++;
                SkipWhitespace();

                if (Peek() == '}')
                {
                    at++;
                    return json;
                }

                while (true)
                {

                    SkipWhitespace();

                    if (Peek() != '"')
                        throw Fail("expected a property name");

                    var name = ParseString();

                    // Also two names alike as read, e.g. "\uD800" and "\uDC00", both U+FFFD.
                    if (!named.Add(name))
                        throw Fail($"the property '{name}' is named twice");

                    SkipWhitespace();

                    if (Peek() != ':')
                        throw Fail("expected ':'");

                    at++;
                    SkipWhitespace();

                    json.Add(new JProperty(name, ParseValue(Depth + 1)));
                    SkipWhitespace();

                    var next = Peek();

                    if (next == ',')
                    {
                        at++;
                        continue;
                    }

                    if (next == '}')
                    {
                        at++;
                        return json;
                    }

                    throw Fail("expected ',' or '}'");

                }

            }

            private JArray ParseArray(Int32 Depth)
            {

                var json = new JArray();

                at++;
                SkipWhitespace();

                if (Peek() == ']')
                {
                    at++;
                    return json;
                }

                while (true)
                {

                    SkipWhitespace();
                    json.Add(ParseValue(Depth + 1));
                    SkipWhitespace();

                    var next = Peek();

                    if (next == ',')
                    {
                        at++;
                        continue;
                    }

                    if (next == ']')
                    {
                        at++;
                        return json;
                    }

                    throw Fail("expected ',' or ']'");

                }

            }

            /// <summary>
            /// The string the parser is at, at its opening quote: its UTF-16 code units as written or escaped, an unpaired
            /// surrogate as U+FFFD, as WWCP_POI.TS reads it.
            /// </summary>
            private String ParseString()
            {

                at++;
                builder.Clear();

                while (true)
                {

                    // The characters up to the next quote, backslash or control character, at once.
                    var span   = window.Span;
                    var start  = at;

                    while (at < span.Length)
                    {
                        var c = span[at];
                        if (c == '"' || c == '\\' || c < 0x20)
                            break;
                        at++;
                    }

                    builder.Append(span[start..at]);

                    var next = Peek();

                    if (next < 0)
                        throw Fail("unterminated string");

                    if (next == '"')
                    {
                        at++;
                        return WellFormed(builder.ToString());
                    }

                    if (next < 0x20)
                        throw Fail("a control character within a string");

                    if (next != '\\')
                        continue;

                    at++;

                    switch (Peek())
                    {

                        case '"':   builder.Append('"');   break;
                        case '\\':  builder.Append('\\');  break;
                        case '/':   builder.Append('/');   break;
                        case 'b':   builder.Append('\b');  break;
                        case 'f':   builder.Append('\f');  break;
                        case 'n':   builder.Append('\n');  break;
                        case 'r':   builder.Append('\r');  break;
                        case 't':   builder.Append('\t');  break;

                        case 'u':
                            var unit = 0;
                            for (var i = 1; i <= 4; i++)
                            {
                                var digit = HexDigit(Peek(i));
                                if (digit < 0)
                                    throw Fail("an invalid \\u escape");
                                unit = unit * 16 + digit;
                            }
                            builder.Append((Char) unit);
                            at += 4;
                            break;

                        default:
                            throw Fail("an invalid escape");

                    }

                    at++;

                }

            }

            /// <summary>
            /// The given string, an unpaired surrogate in it U+FFFD, as WWCP_POI.TS reads it and canonical JSON writes it
            /// (Styx section 2.3): a property is ordered and compared by the character canonical JSON writes for it. A
            /// surrogate pair, escaped or not, stays the character it encodes. Newtonsoft read an escaped one so as well.
            /// </summary>
            private static String WellFormed(String Text)
            {

                if (Text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') < 0)
                    return Text;

                var chars = Text.ToCharArray();

                for (var i = 0; i < chars.Length; i++)
                {

                    if (Char.IsHighSurrogate(chars[i]) && i + 1 < chars.Length && Char.IsLowSurrogate(chars[i + 1]))
                        i++;

                    else if (Char.IsSurrogate(chars[i]))
                        chars[i] = '�';

                }

                return new String(chars);

            }

            private static Int32 HexDigit(Int32 c)

                => c >= '0' && c <= '9' ? c - '0'
                 : c >= 'a' && c <= 'f' ? c - 'a' + 10
                 : c >= 'A' && c <= 'F' ? c - 'A' + 10
                 : -1;

            private static Boolean IsDigit(Int32 c)
                => c >= '0' && c <= '9';

            /// <summary>
            /// The number the parser is at, as WWCP_POI.TS reads it: the longest number of RFC 8259 there, which ends
            /// before e.g. the second digit of 01 or the point of 1., a whole number as Int64 or BigInteger, one with a
            /// fraction or an exponent as the decimal it is written as, if a decimal holds it.
            /// </summary>
            private JValue ParseNumber()
            {

                var length    = 0;
                var negative  = Peek() == '-';

                if (negative)
                    length++;

                if (Peek(length) == '0')
                    length++;

                else if (Peek(length) >= '1' && Peek(length) <= '9')
                    while (IsDigit(Peek(length)))
                        length++;

                else
                    throw Fail("an invalid number");

                var integerEnd  = length;
                var fraction    = 0;
                var exponent    = false;

                if (Peek(length) == '.' && IsDigit(Peek(length + 1)))
                {
                    length += 2;
                    while (IsDigit(Peek(length)))
                        length++;
                    fraction = length - integerEnd - 1;
                }

                if (Peek(length) is 'e' or 'E')
                {

                    var sign = Peek(length + 1) is '+' or '-' ? 1 : 0;

                    if (IsDigit(Peek(length + 1 + sign)))
                    {
                        exponent  = true;
                        length   += 2 + sign;
                        while (IsDigit(Peek(length)))
                            length++;
                    }

                }

                var digits = integerEnd - (negative ? 1 : 0) + fraction;

                // Up to 18 digits and no exponent, the most numbers, a decimal or Int64 holds exactly as written.
                if (!exponent && digits <= 18)
                {

                    var mantissa = 0L;

                    for (var i = negative ? 1 : 0; i < length; i++)
                    {
                        var c = Peek(i);
                        if (c != '.')
                            mantissa = mantissa * 10 + (c - '0');
                    }

                    at += length;

                    if (fraction == 0)
                        return new JValue(negative ? -mantissa : mantissa);

                    return new JValue(new Decimal((Int32) mantissa, (Int32) (mantissa >> 32), 0, negative && mantissa != 0, (Byte) fraction));

                }

                builder.Clear();
                for (var i = 0; i < length; i++)
                    builder.Append((Char) Peek(i));

                var text = builder.ToString();

                // A whole number of any size: Newtonsoft reads one beyond Int64 as a BigInteger.
                if (fraction == 0 && !exponent)
                {

                    at += length;

                    return Int64.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)
                               ? new JValue(whole)
                               : new JValue(BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));

                }

                if (WhyNoDecimal(text) is String why)
                    throw new JsonReaderException(why);

                at += length;

                return new JValue(DecimalOf(text));

            }

        }

        #endregion

        #region (private static) WhyNoDecimal(Number)

        private static readonly BigInteger MaxDecimalMantissa  = (BigInteger.One << 96) - 1;
        private static readonly BigInteger MaxSafeScale        = (BigInteger.One << 53) - 1;

        /// <summary>
        /// Why a decimal does not hold the given JSON number as written, with as many decimal places, or null where it
        /// does: an integer, which Newtonsoft reads as an integer, always. In the words of WWCP_POI.TS (Decimal.parse).
        /// </summary>
        private static String? WhyNoDecimal(String Number)
        {

            var e            = Number.IndexOfAny(['e', 'E']);
            var significand  = e < 0 ? Number : Number[..e];
            var point        = significand.IndexOf('.');

            if (e < 0 && point < 0)
                return null;

            var exponent     = e < 0 ? BigInteger.Zero : BigInteger.Parse(Number[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var mantissa     = BigInteger.Abs(BigInteger.Parse(point < 0 ? significand : significand.Remove(point, 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            var scale        = (point < 0 ? 0 : significand.Length - point - 1) - exponent;

            if (BigInteger.Abs(scale) > MaxSafeScale)
                return $"The number '{Number}' can not be held as a decimal!";

            if (scale < 0)
            {

                if (-scale > 1000)
                    return $"The number '{Number}' can not be held as a decimal!";

                mantissa *= BigInteger.Pow(10, (Int32) (-scale));
                scale     = 0;

            }

            if (scale > 28)
                return $"The number '{Number}' has more than 28 decimal places, which a decimal can not hold!";

            if (mantissa > MaxDecimalMantissa)
                return $"The mantissa of the number '{Number}' is above 96 bits, which a decimal can not hold!";

            return null;

        }

        #endregion

        #region (private static) DecimalOf(Number)

        /// <summary>
        /// The decimal of the given JSON number a decimal holds, as WWCP_POI.TS reads it (Decimal.parse): its digits the
        /// mantissa, its decimal places those it is written with less its exponent, at least none. 1.50 is 1.50, 1.5e1 is
        /// 15, 0e-28 is 0 with 28 decimal places, -0.0 is 0.0.
        /// </summary>
        private static Decimal DecimalOf(String Number)
        {

            var e            = Number.IndexOfAny(['e', 'E']);
            var significand  = e < 0 ? Number : Number[..e];
            var point        = significand.IndexOf('.');
            var exponent     = e < 0 ? BigInteger.Zero : BigInteger.Parse(Number[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var mantissa     = BigInteger.Abs(BigInteger.Parse(point < 0 ? significand : significand.Remove(point, 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            var scale        = (point < 0 ? 0 : significand.Length - point - 1) - exponent;

            if (scale < 0)
            {
                mantissa *= BigInteger.Pow(10, (Int32) (-scale));
                scale     = 0;
            }

            var bits = new Byte[12];
            mantissa.TryWriteBytes(bits, out _, isUnsigned: true, isBigEndian: false);

            return new Decimal(BitConverter.ToInt32(bits, 0),
                               BitConverter.ToInt32(bits, 4),
                               BitConverter.ToInt32(bits, 8),
                               Number[0] == '-' && !mantissa.IsZero,
                               (Byte) scale);

        }

        #endregion

        #region Number              (Value)

        /// <summary>
        /// A decimal as JSON: one without decimal places as the integer it is, as its canonical JSON and its CBOR write
        /// it anyway; one with decimal places as the decimal it is, with them.
        /// </summary>
        /// <remarks>
        /// Every writer of a POI3 entity writes its decimals so. Newtonsoft writes the decimal 22000 as 22000.0, a
        /// decimal with one decimal place, which a reader takes for other content: a roaming network with other ETags, a
        /// change set whose signatures no longer fit it, a commit of another identification. As an integer it writes
        /// 22000. Neither the canonical JSON nor the CBOR changes, and so neither do ETags, signatures and
        /// identifications. And as JSON read from a text has the integer 22000 as well, JToken.DeepEquals takes the
        /// JSON of an entity and the same JSON read again for the same.
        /// </remarks>
        internal static JValue Number(Decimal Value)

            => IsWhole(Value)
                   ? new JValue((Int64) Value)
                   : new JValue(Value);

        #endregion

        #region GeoCoordinateJSON   (GeoCoordinate)

        /// <summary>
        /// The JSON representation of the given geographical coordinate, embedded, as Styx writes it, but its latitude,
        /// longitude and altitude as decimals, each with the text of its double: written as doubles, the deterministic CBOR
        /// of a POI3 entity had them as floats, while the CBOR of its canonical JSON has a number with decimal places as a
        /// decimal fraction (tag 4, SPECIFICATION.md, section 1), and so its CBOR ETag would be another one.
        /// </summary>
        internal static JObject GeoCoordinateJSON(GeoCoordinate GeoCoordinate)
        {

            // Made anew: Newtonsoft keeps the type of a value it replaces, and so a double.
            return new JObject(GeoCoordinate.ToJSON(Embedded: true).
                                   Properties().
                                   Select(property => new JProperty(property.Name,
                                                                    property.Value.Type == JTokenType.Float
                                                                        ? Number(Decimal.Parse(property.Value.Value<Double>().ToString("R", CultureInfo.InvariantCulture),
                                                                                               NumberStyles.Float,
                                                                                               CultureInfo.InvariantCulture))
                                                                        : property.Value)));

        }

        #endregion

        #region (private static) IsWhole(Value)

        /// <summary>
        /// Whether the given decimal is one without decimal places that is written as an integer: within 64 bits, and
        /// not the negative zero.
        /// </summary>
        private static Boolean IsWhole(Decimal Value)

            => Value.Scale == 0                              &&
               !(Value == 0 && Decimal.IsNegative(Value))   &&
               Value >= Int64.MinValue && Value <= Int64.MaxValue;

        #endregion

        #region WholeNumbersAsIntegers(JSON)

        /// <summary>
        /// The given JSON with every decimal without decimal places as the integer it is, as Number() writes it: for
        /// JSON with decimals not written by POI3 itself, e.g. the values and the metadata a change set is given.
        /// Changed in place, for JSON made for the purpose, e.g. by ToJSON(); the JSON given is the one returned.
        /// </summary>
        internal static T WholeNumbersAsIntegers<T>(T JSON)
            where T : JToken
        {

            switch (JSON)
            {

                case JValue { Value: Decimal number } value when IsWhole(number):
                    value.Value = (Int64) number;
                    break;

                case JContainer container:
                    foreach (var child in container.Children())
                        WholeNumbersAsIntegers(child);
                    break;

            }

            return JSON;

        }

        #endregion

        #region SameContent(Value1, Value2)

        /// <summary>
        /// Whether the given values are the same content - the same canonical JSON - absent meaning null: the integer
        /// 22000 is the decimal 22000, as the model holds it, and the decimal 22000.0 is not. JToken.DeepEquals has it
        /// the other way round, as it compares numbers of different types as different and decimals by their values.
        /// </summary>
        internal static Boolean SameContent(JToken? Value1,
                                            JToken? Value2)

            => Value1 is null || Value2 is null
                   ? Value1 is null && Value2 is null
                   : CanonicalJSON.Serialize(Value1) == CanonicalJSON.Serialize(Value2);

        #endregion

        #region SameValue(Value1, Value2)

        /// <summary>
        /// Whether the given values are the same, their numbers compared by what they are worth, whatever their JSON
        /// type and their decimal places: 6, 6.0 and 6.00 are; null means absent. The question whether something
        /// changed - of a merge, of the differences an importer commits, of what groups give - as JToken.DeepEquals
        /// answered it while every decimal was written as a decimal: an importer computing a price per hour of 6.0 from
        /// one per minute of 0.1 does not change the price 6.
        /// </summary>
        /// <remarks>
        /// Not the question whether a value is the content it was: an old value is compared as canonical JSON
        /// (SameContent), and so is a merge commit with the merge of its parents.
        /// </remarks>
        internal static Boolean SameValue(JToken? Value1,
                                          JToken? Value2)
        {

            if (Value1 is null || Value2 is null)
                return Value1 is null && Value2 is null;

            // E.g. the own properties of an entity a virtual merge base took of a version.
            if (ReferenceEquals(Value1, Value2))
                return true;

            switch (Value1)
            {

                case JValue value1 when Value2 is JValue value2:

                    if (value1.Type is JTokenType.Integer or JTokenType.Float &&
                        value2.Type is JTokenType.Integer or JTokenType.Float)
                    {

                        if (value1.Value is Double or Single || value2.Value is Double or Single)
                            return Convert.ToDouble(value1.Value, CultureInfo.InvariantCulture) == Convert.ToDouble(value2.Value, CultureInfo.InvariantCulture);

                        try
                        {
                            return Convert.ToDecimal(value1.Value, CultureInfo.InvariantCulture) == Convert.ToDecimal(value2.Value, CultureInfo.InvariantCulture);
                        }
                        catch (OverflowException)
                        {
                            return JToken.DeepEquals(value1, value2);
                        }

                    }

                    return JToken.DeepEquals(value1, value2);

                case JArray array1 when Value2 is JArray array2:

                    if (array1.Count != array2.Count)
                        return false;

                    for (var index = 0; index < array1.Count; index++)
                        if (!SameValue(array1[index], array2[index]))
                            return false;

                    return true;

                case JObject object1 when Value2 is JObject object2:

                    if (object1.Count != object2.Count)
                        return false;

                    foreach (var property in object1.Properties())
                        if (!object2.TryGetValue(property.Name, out var other) || !SameValue(property.Value, other))
                            return false;

                    return true;

                case JProperty property1 when Value2 is JProperty property2:

                    return property1.Name == property2.Name && SameValue(property1.Value, property2.Value);

                default:
                    return JToken.DeepEquals(Value1, Value2);

            }

        }

        #endregion

        #region WithArticle(NounPhrase, Capitalized = true)

        /// <summary>
        /// The given noun phrase with its indefinite article, as it is spoken before its first letter: "An EVSE group",
        /// "An e-mobility provider", "An ENERGY price component", "A public key", "A user interface feature". A, E, I and O
        /// take "an", every other letter "a". WWCP_POI.TS says it alike.
        /// </summary>
        /// <param name="NounPhrase">A noun phrase, e.g. "EVSE group of the charging tariff offer 'O1'".</param>
        /// <param name="Capitalized">Whether it starts a sentence: "An", else "an".</param>
        internal static String WithArticle(String   NounPhrase,
                                           Boolean  Capitalized   = true)
        {

            var an = NounPhrase.Length > 0 && "aeioAEIO".Contains(NounPhrase[0]);

            return (an
                        ? Capitalized ? "An " : "an "
                        : Capitalized ? "A "  : "a ") + NounPhrase;

        }

        #endregion

        #region NumberText(Value)

        /// <summary>
        /// A number, to say it in an error response, as WWCP_POI.TS says it: in no culture of this machine, without
        /// trailing zeros, e.g. "22000.5", not "22000,5" on a German one, nor "22000.50".
        /// </summary>
        internal static String NumberText(Decimal Value)
        {

            var text = Value.ToString("0.############################", CultureInfo.InvariantCulture);

            return text == "-0" ? "0" : text;

        }

        #endregion

        #region ContentText(Value)

        /// <summary>
        /// A value as its content is, its canonical JSON, to say it in an error response; "absent" for none.
        /// </summary>
        internal static String ContentText(JToken? Value)

            => Value is null
                   ? "absent"
                   : CanonicalJSON.Serialize(Value);

        #endregion

        #region TryParseI18N        (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional multi-language text.
        /// </summary>
        internal static Boolean TryParseI18N(JObject                           JSON,
                                             String                            PropertyName,
                                             String                            PropertyDescription,
                                             out ImmutableI18NString?          Value,
                                             [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = null;

            if (JSON.ParseOptionalJSON(PropertyName,
                                       PropertyDescription,
                                       ImmutableI18NString.TryParse,
                                       out ImmutableI18NString? value,
                                       out ErrorResponse))
            {

                if (ErrorResponse is not null)
                    return false;

                Value = value;

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryParseString      (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional text.
        /// </summary>
        internal static Boolean TryParseString(JObject                           JSON,
                                               String                            PropertyName,
                                               String                            PropertyDescription,
                                               out String?                       Value,
                                               [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = null;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token.Type != JTokenType.String)
            {
                ErrorResponse = $"The {PropertyDescription} must be a text!";
                return false;
            }

            Value          = token.Value<String>();
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseText<T>     (JSON, PropertyName, PropertyDescription, Parser, out Value, out ErrorResponse)

        /// <summary>
        /// An optional value given as a text, e.g. an identification or a phone number.
        /// </summary>
        internal static Boolean TryParseText<T>(JObject                           JSON,
                                                String                            PropertyName,
                                                String                            PropertyDescription,
                                                POITextParser<T>                  Parser,
                                                out T?                            Value,
                                                [NotNullWhen(false)] out String?  ErrorResponse)

            where T : struct

        {

            Value = null;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token.Type != JTokenType.String || !Parser(token.Value<String>() ?? "", out var value))
            {
                ErrorResponse = $"Invalid {PropertyDescription} '{token}'!";
                return false;
            }

            Value          = value;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseAddress     (JSON, out Address, out ErrorResponse)

        /// <summary>
        /// An optional address.
        /// </summary>
        internal static Boolean TryParseAddress(JObject                           JSON,
                                                out Address?                      Address,
                                                [NotNullWhen(false)] out String?  ErrorResponse)

            => TryParseAddress(JSON, PropertyKeys.Address, "address", out Address, out ErrorResponse);


        /// <summary>
        /// An optional address, e.g. of an entrance.
        /// </summary>
        internal static Boolean TryParseAddress(JObject                           JSON,
                                                String                            PropertyName,
                                                String                            PropertyDescription,
                                                out Address?                      Address,
                                                [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Address = null;

            if (JSON[PropertyName] is not JToken addressJSON)
            {
                ErrorResponse = null;
                return true;
            }

            if (addressJSON is not JObject addressObject)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON object!";
                return false;
            }

            if (!Address.TryParse(addressObject, out Address, out var addressError))
            {
                ErrorResponse = $"Invalid {PropertyDescription}: " + addressError;
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region TryParseGeoLocation (JSON, out GeoLocation, out ErrorResponse)

        /// <summary>
        /// An optional geographical location.
        /// </summary>
        internal static Boolean TryParseGeoLocation(JObject                           JSON,
                                                    out GeoCoordinate?                GeoLocation,
                                                    [NotNullWhen(false)] out String?  ErrorResponse)

            => TryParseGeoLocation(JSON, PropertyKeys.GeoLocation, "geo location", out GeoLocation, out ErrorResponse);


        /// <summary>
        /// An optional geographical location, e.g. of an entrance.
        /// </summary>
        internal static Boolean TryParseGeoLocation(JObject                           JSON,
                                                    String                            PropertyName,
                                                    String                            PropertyDescription,
                                                    out GeoCoordinate?                GeoLocation,
                                                    [NotNullWhen(false)] out String?  ErrorResponse)
        {

            GeoLocation = null;

            if (JSON[PropertyName] is not JToken geoLocationJSON)
            {
                ErrorResponse = null;
                return true;
            }

            if (geoLocationJSON is not JObject geoLocationObject)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON object!";
                return false;
            }

            if (!TryParseGeoCoordinate(geoLocationObject, out var geoLocation, out var geoLocationError))
            {
                ErrorResponse = $"Invalid {PropertyDescription}: " + geoLocationError;
                return false;
            }

            GeoLocation    = geoLocation;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseGeoCoordinate(JSON, out GeoCoordinate, out ErrorResponse)

        /// <summary>
        /// A geographical coordinate, its numbers the doubles their texts are.
        /// </summary>
        /// <remarks>
        /// Read as decimals, as the POI JSON is, a coordinate's numbers are exactly their texts, but a decimal cast to
        /// a double is not always the double its text is: 51.050599999999996, the sum of two doubles, became 51.0506,
        /// and the roaming network read again would not have the ETags it was written with. Parsed from their texts,
        /// they are the doubles that were written.
        /// </remarks>
        internal static Boolean TryParseGeoCoordinate(JObject                           JSON,
                                                      out GeoCoordinate                 GeoCoordinate,
                                                      [NotNullWhen(false)] out String?  ErrorResponse)
        {

            var exact = (JObject) JSON.DeepClone();

            foreach (var number in exact.Properties().Select(property => property.Value).OfType<JValue>().Where(value => value.Value is Decimal))
                number.Value = Double.Parse(((Decimal) number.Value!).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

            return org.GraphDefined.Vanaheimr.Aegir.GeoCoordinate.TryParse(exact, out GeoCoordinate, out ErrorResponse);

        }

        #endregion

        #region TryParseSeconds     (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional, not negative duration, given in seconds.
        /// </summary>
        internal static Boolean TryParseSeconds(JObject                           JSON,
                                                String                            PropertyName,
                                                String                            PropertyDescription,
                                                out TimeSpan?                     Value,
                                                [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = null;

            if (JSON.ParseOptional(PropertyName, PropertyDescription, out Decimal? seconds, out ErrorResponse) &&
                ErrorResponse is not null)
            {
                return false;
            }

            if (seconds < 0)
            {
                ErrorResponse = $"The {PropertyDescription} must not be negative!";
                return false;
            }

            Value          = seconds.HasValue ? FromSeconds(seconds.Value) : null;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseNonNegative (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional number, not negative, e.g. a distance in meters.
        /// </summary>
        internal static Boolean TryParseNonNegative(JObject                           JSON,
                                                    String                            PropertyName,
                                                    String                            PropertyDescription,
                                                    out Decimal?                      Value,
                                                    [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = null;

            if (JSON.ParseOptional(PropertyName, PropertyDescription, out Decimal? number, out ErrorResponse) &&
                ErrorResponse is not null)
            {
                return false;
            }

            if (number < 0)
            {
                ErrorResponse = $"The {PropertyDescription} must not be negative!";
                return false;
            }

            Value          = number;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseInteger     (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional integer, e.g. the priority of a group: a JSON number without fraction, neither a text nor 1.0.
        /// </summary>
        internal static Boolean TryParseInteger(JObject                           JSON,
                                                String                            PropertyName,
                                                String                            PropertyDescription,
                                                out Int32?                        Value,
                                                [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Value = null;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token.Type != JTokenType.Integer)
            {
                ErrorResponse = $"The {PropertyDescription} must be an integer!";
                return false;
            }

            if (!TryParseInteger(token, Int32.MinValue, Int32.MaxValue, out var value))
            {
                ErrorResponse = $"The {PropertyDescription} must be an integer from {Int32.MinValue} to {Int32.MaxValue}!";
                return false;
            }

            Value          = (Int32) value;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseInteger(Token, Min, Max, out Value)

        /// <summary>
        /// Try to parse an integer within the given limits: Newtonsoft reads one beyond 64 bits as a BigInteger, which
        /// Value&lt;Int64&gt;() throws on, and a cast to fewer bits makes another number of one beyond them.
        /// </summary>
        internal static Boolean TryParseInteger(JToken? Token, Int64 Min, Int64 Max, out Int64 Value)
        {

            Value = 0;

            if (Token is not JValue { Type: JTokenType.Integer } integer)
                return false;

            // Of any integer type: JSON not read, but made here, holds those of the properties it was made of, e.g. a Byte.
            var number = integer.Value is BigInteger given
                             ? given
                             : new BigInteger(Convert.ToDecimal(integer.Value, CultureInfo.InvariantCulture));

            if (number < Min || number > Max)
                return false;

            Value = (Int64) number;
            return true;

        }

        #endregion

        #region Seconds             (Duration)

        /// <summary>
        /// The given duration in seconds, as JSON: a whole number of them as an integer, see Number().
        /// </summary>
        internal static JValue Seconds(TimeSpan Duration)

            => Number((Decimal) Duration.Ticks / TimeSpan.TicksPerSecond);

        #endregion

        #region FromSeconds         (Seconds)

        /// <summary>
        /// The duration of the given seconds.
        /// </summary>
        internal static TimeSpan FromSeconds(Decimal Seconds)

            => TimeSpan.FromTicks((Int64) (Seconds * TimeSpan.TicksPerSecond));

        #endregion

        #region TryParseName<TEnum> (Text, out Value)

        /// <summary>
        /// A value of the given enumeration by its exact name, e.g. a payment option; not by its number.
        /// </summary>
        internal static Boolean TryParseName<TEnum>(String     Text,
                                                    out TEnum  Value)

            where TEnum : struct, Enum

            => Enum.TryParse(Text, ignoreCase: false, out Value) &&
               Enum.IsDefined(Value) &&
               Value.ToString() == Text;

        #endregion

        #region TryParseTimestamp(Text, out Timestamp, Styles = AssumeUniversal)

        /// <summary>
        /// A point in time as DateTimeOffset.TryParse(...) reads it, but none at 24 o'clock: .NET 11 takes "24:00:00" as
        /// midnight of the next day, so that one moment would have two spellings.
        /// </summary>
        internal static Boolean TryParseTimestamp(String?             Text,
                                                  out DateTimeOffset  Timestamp,
                                                  DateTimeStyles      Styles   = DateTimeStyles.AssumeUniversal)
        {

            Timestamp = default;

            return Text is not null &&
                   !Hour24().IsMatch(Text) &&
                   DateTimeOffset.TryParse(Text, CultureInfo.InvariantCulture, Styles, out Timestamp);

        }

        /// <summary>
        /// The hour 24 in front of its minutes, but neither the minute nor the second 24.
        /// </summary>
        [GeneratedRegex("(?<![0-9:])24:")]
        private static partial Regex Hour24();

        #endregion

        #region TryAsDecimal(this Token, out Value)

        /// <summary>
        /// The decimal the given JSON number is written as; none, where it is beyond the range of Decimal, which is
        /// AsDecimal() throwing, also of a whole number Newtonsoft read as a BigInteger.
        /// </summary>
        internal static Boolean TryAsDecimal(this JToken  Token,
                                             out Decimal  Value)
        {

            try
            {
                Value = Token.AsDecimal();
                return true;
            }
            catch (Exception e) when (e is OverflowException or InvalidCastException)
            {
                Value = 0m;
                return false;
            }

        }

        #endregion

        #region TryParseFlags<TEnum>(JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// Optional flags, given as an array of their names.
        /// </summary>
        internal static Boolean TryParseFlags<TEnum>(JObject                           JSON,
                                                     String                            PropertyName,
                                                     String                            PropertyDescription,
                                                     out TEnum                         Value,
                                                     [NotNullWhen(false)] out String?  ErrorResponse)

            where TEnum : struct, Enum

        {

            Value = default;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JArray array)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON array!";
                return false;
            }

            var flags = 0L;

            foreach (var item in array)
            {

                // Names only, exactly: Enum.TryParse would also take numbers and names with blanks around them.
                if (item.Type != JTokenType.String ||
                    !Enum.GetNames<TEnum>().Contains(item.Value<String>(), StringComparer.Ordinal) ||
                    !Enum.TryParse<TEnum>(item.Value<String>(), ignoreCase: false, out var flag) ||
                    !Enum.IsDefined(flag) ||
                    Convert.ToInt64(flag) == 0)
                {
                    ErrorResponse = $"Invalid {PropertyDescription} '{item}'!";
                    return false;
                }

                flags |= Convert.ToInt64(flag);

            }

            Value          = (TEnum) Enum.ToObject(typeof(TEnum), flags);
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region FlagsToJSON<TEnum>  (Flags)

        /// <summary>
        /// The names of the set flags, without the empty one, in the order of their values.
        /// </summary>
        internal static JArray FlagsToJSON<TEnum>(TEnum Flags)

            where TEnum : struct, Enum

            => new (Enum.GetValues<TEnum>().
                         Where (flag => Convert.ToInt64(flag) != 0 && Flags.HasFlag(flag)).
                         Select(flag => flag.ToString()));

        #endregion

        #region TryParseEnum<TEnum> (JSON, PropertyName, PropertyDescription, out Value, out ErrorResponse)

        /// <summary>
        /// An optional value given by its name, e.g. a voltage level.
        /// </summary>
        internal static Boolean TryParseEnum<TEnum>(JObject                           JSON,
                                                    String                            PropertyName,
                                                    String                            PropertyDescription,
                                                    out TEnum?                        Value,
                                                    [NotNullWhen(false)] out String?  ErrorResponse)

            where TEnum : struct, Enum

        {

            Value = null;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token.Type != JTokenType.String ||
                !Enum.TryParse<TEnum>(token.Value<String>(), ignoreCase: false, out var value) ||
                !Enum.IsDefined(value) ||
                value.ToString() != token.Value<String>())
            {
                ErrorResponse = $"Invalid {PropertyDescription} '{token}'!";
                return false;
            }

            Value          = value;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseStrings     (JSON, PropertyName, PropertyDescription, out Values, out ErrorResponse)

        /// <summary>
        /// Optional texts, given as an array, in their given order.
        /// </summary>
        internal static Boolean TryParseStrings(JObject                           JSON,
                                                String                            PropertyName,
                                                String                            PropertyDescription,
                                                out ImmutableArray<String>        Values,
                                                [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Values = [];

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JArray array || array.Any(item => item.Type != JTokenType.String))
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON array of texts!";
                return false;
            }

            Values         = [.. array.Select(item => item.Value<String>()!)];
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseObjects<T>  (JSON, PropertyName, PropertyDescription, Parser, out Values, out ErrorResponse)

        /// <summary>
        /// Optional embedded values without identifications, given as an array, in their given order, e.g. images.
        /// </summary>
        internal static Boolean TryParseObjects<T>(JObject                           JSON,
                                                   String                            PropertyName,
                                                   String                            PropertyDescription,
                                                   POIObjectParser<T>                Parser,
                                                   out ImmutableArray<T>             Values,
                                                   [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Values = [];

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JArray array)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON array!";
                return false;
            }

            var values = ImmutableArray.CreateBuilder<T>(array.Count);

            foreach (var item in array)
            {

                if (item is not JObject itemJSON)
                {
                    ErrorResponse = $"Invalid {PropertyDescription} '{item.ToString(Newtonsoft.Json.Formatting.None)}'!";
                    return false;
                }

                if (!Parser(itemJSON, out var value, out var error))
                {
                    ErrorResponse = $"Invalid {PropertyDescription} '{item.ToString(Newtonsoft.Json.Formatting.None)}': {error}";
                    return false;
                }

                values.Add(value);

            }

            Values         = values.MoveToImmutable();
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region Distinct<T>         (Values, Key, Description)

        /// <summary>
        /// The given values in their given order, without null entries and without one given twice by its key.
        /// </summary>
        internal static ImmutableArray<T> Distinct<T>(IEnumerable<T>?  Values,
                                                      Func<T, String>  Key,
                                                      String           Description)
        {

            var values = (Values ?? []).ToArray();

            if (values.Any(value => value is null))
                throw new ArgumentException($"{WithArticle(Description)} must not be null!");

            if (values.Select(Key).Distinct(StringComparer.Ordinal).Count() != values.Length)
                throw new ArgumentException($"{WithArticle(Description)} must not be given twice!");

            return [.. values];

        }

        #endregion

        #region TryParseObject<T>   (JSON, PropertyName, PropertyDescription, Parser, out Value, out ErrorResponse)

        /// <summary>
        /// An optional embedded value, e.g. the opening times of a charging pool.
        /// </summary>
        internal static Boolean TryParseObject<T>(JObject                           JSON,
                                                  String                            PropertyName,
                                                  String                            PropertyDescription,
                                                  POIObjectParser<T>                Parser,
                                                  out T?                            Value,
                                                  [NotNullWhen(false)] out String?  ErrorResponse)

            where T : class

        {

            Value = null;

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JObject json)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON object!";
                return false;
            }

            if (!Parser(json, out var value, out var error))
            {
                ErrorResponse = $"Invalid {PropertyDescription}: {error}";
                return false;
            }

            Value          = value;
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseIds<T>      (JSON, PropertyName, PropertyDescription, Parser, out Values, out ErrorResponse)

        /// <summary>
        /// Optional references, given as an array of identifications, in their given order.
        /// </summary>
        internal static Boolean TryParseIds<T>(JObject                           JSON,
                                               String                            PropertyName,
                                               String                            PropertyDescription,
                                               POITextParser<T>                  Parser,
                                               out ImmutableArray<T>             Values,
                                               [NotNullWhen(false)] out String?  ErrorResponse)

            where T : struct

        {

            Values = [];

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JArray array)
            {
                ErrorResponse = $"The {PropertyDescription} must be a JSON array!";
                return false;
            }

            var values = ImmutableArray.CreateBuilder<T>(array.Count);

            foreach (var item in array)
            {

                if (item.Type != JTokenType.String || !Parser(item.Value<String>() ?? "", out var value))
                {
                    ErrorResponse = $"Invalid {PropertyDescription} '{item}'!";
                    return false;
                }

                values.Add(value);

            }

            Values         = values.MoveToImmutable();
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region OrderedIds<T>       (Ids, Description)

        /// <summary>
        /// The given references in the order of their identifications (ordinal), without one given twice.
        /// </summary>
        internal static ImmutableArray<T> OrderedIds<T>(IEnumerable<T>?  Ids,
                                                        String           Description)

            where T : struct

        {

            var ids = (Ids ?? []).ToArray();

            if (ids.Distinct().Count() != ids.Length)
                throw new ArgumentException($"{WithArticle(Description)} must not be given twice!");

            return [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];

        }

        #endregion

        #region UniqueIds<T>        (Ids, Description)

        /// <summary>
        /// The given values in their given order, e.g. languages by preference, without one given twice.
        /// </summary>
        internal static ImmutableArray<T> UniqueIds<T>(IEnumerable<T>?  Ids,
                                                       String           Description)

            where T : struct
        {

            var ids = (Ids ?? []).ToArray();

            if (ids.Distinct().Count() != ids.Length)
                throw new ArgumentException($"{WithArticle(Description)} must not be given twice!");

            return [.. ids];

        }

        #endregion

        #region IdsToJSON<T>        (Ids)

        /// <summary>
        /// The given references as a JSON array of their identifications.
        /// </summary>
        internal static JArray IdsToJSON<T>(IEnumerable<T> Ids)

            where T : struct

            => new (Ids.Select(id => id.ToString()));

        #endregion

        #region TryParseChildren<T> (JSON, PropertyName, IdsPropertyName, Description, Parser, out Children, out ErrorResponse)

        /// <summary>
        /// The optional embedded children of an entity, e.g. the charging stations of a charging pool.
        /// They must be given completely: their identifications alone are refused.
        /// </summary>
        internal static Boolean TryParseChildren<T>(JObject                           JSON,
                                                    String                            PropertyName,
                                                    String                            IdsPropertyName,
                                                    String                            Description,
                                                    POIObjectParser<T>                Parser,
                                                    out ImmutableArray<T>             Children,
                                                    [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Children = [];

            if (JSON[IdsPropertyName] is not null)
            {
                ErrorResponse = $"The {Description} must be given completely in '{PropertyName}', not by '{IdsPropertyName}'!";
                return false;
            }

            if (JSON[PropertyName] is not JToken token)
            {
                ErrorResponse = null;
                return true;
            }

            if (token is not JArray array)
            {
                ErrorResponse = $"The {Description} must be a JSON array!";
                return false;
            }

            var children = ImmutableArray.CreateBuilder<T>(array.Count);

            foreach (var item in array)
            {

                if (item is not JObject itemJSON)
                {
                    ErrorResponse = $"The {Description} must be JSON objects!";
                    return false;
                }

                if (!Parser(itemJSON, out var child, out var childError))
                {
                    ErrorResponse = childError;
                    return false;
                }

                children.Add(child);

            }

            Children       = children.MoveToImmutable();
            ErrorResponse  = null;
            return true;

        }

        #endregion

        #region TryParseEMailAddress(Value, PropertyDescription, out EMailAddress, out ErrorResponse)

        /// <summary>
        /// An optional e-mail address, as its text: "info@example.org", or with the name of its owner,
        /// "Example Hotline &lt;hotline@example.org&gt;", as EMailAddress.ToString() writes it.
        /// </summary>
        internal static Boolean TryParseEMailAddress(JToken?                           Value,
                                                      String                            PropertyDescription,
                                                      out EMailAddress?                 EMailAddress,
                                                      [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (Value is null)
            {
                EMailAddress   = null;
                ErrorResponse  = null;
                return true;
            }

            if (Value.Type != JTokenType.String)
            {
                EMailAddress   = null;
                ErrorResponse  = $"Invalid {PropertyDescription} '{Value}'!";
                return false;
            }

            return TryParseEMailAddress(Value.Value<String>(), PropertyDescription, out EMailAddress, out ErrorResponse);

        }

        internal static Boolean TryParseEMailAddress(String?                           Text,
                                                      String                            PropertyDescription,
                                                      out EMailAddress?                 EMailAddress,
                                                      [NotNullWhen(false)] out String?  ErrorResponse)
        {

            EMailAddress   = null;
            ErrorResponse  = null;

            if (Text is null)
                return true;

            try
            {
                EMailAddress = EMailAddress.Parse(Text);
            }
            catch (Exception)
            { }

            if (EMailAddress is null)
            {
                ErrorResponse = $"Invalid {PropertyDescription} '{Text}'!";
                return false;
            }

            return true;

        }

        #endregion

        #region TryParseContact(JSON, out Logo, out Address, ..., out DataLicenses, out ErrorResponse)

        /// <summary>
        /// The optional contact data and data licenses of the given JSON representation of an organization, e.g. an
        /// e-mobility provider or a manufacturer, as a charging station operator writes them: its logo, as "logos" of at
        /// most one { "uri" }, its address, geo location, telephone number, e-mail address, homepage, hotline and the URL
        /// of its terms and conditions.
        /// </summary>
        internal static Boolean TryParseContact(JObject                           JSON,
                                                out URL?                          Logo,
                                                out Address?                      Address,
                                                out GeoCoordinate?                GeoLocation,
                                                out PhoneNumber?                  Telephone,
                                                out EMailAddress?                 EMailAddress,
                                                out URL?                          Homepage,
                                                out PhoneNumber?                  HotlinePhoneNumber,
                                                out URL?                          TermsAndConditionsURL,
                                                out ImmutableArray<DataLicense>   DataLicenses,
                                                [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Logo                   = null;
            Address                = null;
            GeoLocation            = null;
            Telephone              = null;
            EMailAddress           = null;
            Homepage               = null;
            HotlinePhoneNumber     = null;
            TermsAndConditionsURL  = null;
            DataLicenses           = [];

            if (JSON[ContactKeys.Logos] is JToken logosJSON)
            {

                if (logosJSON is not JArray logosArray || logosArray.Count > 1 ||
                    (logosArray.Count == 1 && logosArray[0] is not JObject))
                {
                    ErrorResponse = "The logos must be a JSON array of at most one logo object!";
                    return false;
                }

                if (logosArray.Count == 1)
                {

                    if (!TryParseText((JObject) logosArray[0], ContactKeys.LogoURI, "logo URI", URL.TryParse, out Logo, out ErrorResponse))
                        return false;

                    if (Logo is null)
                    {
                        ErrorResponse = "A logo requires an URI!";
                        return false;
                    }

                }

            }

            if (!TryParseAddress     (JSON, ContactKeys.Address,             "address",                   out Address,      out ErrorResponse) ||
                !TryParseGeoLocation (JSON, ContactKeys.GeoLocation,         "geo location",              out GeoLocation,  out ErrorResponse) ||
                !TryParseText        (JSON, ContactKeys.Telephone,           "telephone number",          PhoneNumber.TryParse, out Telephone,              out ErrorResponse) ||
                !TryParseEMailAddress(JSON[ ContactKeys.EMailAddress],       "e-mail address",            out EMailAddress, out ErrorResponse) ||
                !TryParseText        (JSON, ContactKeys.Homepage,            "homepage",                  URL.        TryParse, out Homepage,               out ErrorResponse) ||
                !TryParseText        (JSON, ContactKeys.HotlinePhoneNumber,  "hotline phone number",      PhoneNumber.TryParse, out HotlinePhoneNumber,     out ErrorResponse) ||
                !TryParseText        (JSON, ContactKeys.TermsAndConditions,  "terms and conditions URL",  URL.        TryParse, out TermsAndConditionsURL,  out ErrorResponse))
            {
                return false;
            }

            return POIDataLicenses.TryParse(JSON[ContactKeys.DataLicenses],
                                            JSON[ContactKeys.DataLicenseIds],
                                            out DataLicenses,
                                            out ErrorResponse);

        }

        #endregion

    }

}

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

using System.Text;
using System.Text.RegularExpressions;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Ids
{

    /// <summary>
    /// The identifications of charging station operators, charging pools, charging stations and EVSEs are read without
    /// their regular expressions: exactly as the regular expressions read them, compared here with many texts, valid,
    /// almost valid and random.
    /// </summary>
    [TestFixture]
    public class IdSyntaxEquivalenceTests
    {

        #region Data

        // Letters which become ASCII in upper case (ı, ſ), which are none (İ, the Kelvin sign, fullwidth letters), digits
        // which are not ASCII (Arabic-Indic, fullwidth), and whitespace Trim removes, a line feed among it.
        private const String Alphabet = "DEGFdegfPSEpse09az*Z*E*\u0131\u017F\u0130\u212A\uFF21\uFF45\u0663\uFF11- _.\t\n\u00A0";

        #endregion

        #region (private static) The reading of the regular expressions

        private static Boolean OperatorIdAsTheRegexReadsIt(String? Text, out Country? CountryCode, out String? Suffix)
        {

            CountryCode  = null;
            Suffix       = null;

            if (Text is null)
                return false;

            Text = Text.Trim();

            if (Text.IsNullOrEmpty())
                return false;

            var matches = ChargingStationOperator_Id.ChargingStationOperatorId_RegEx.Matches(Text.ToUpperInvariant());

            if (matches.Count != 1 || !Country.TryParseAlpha2Code(matches[0].Groups[1].Value, out var country))
                return false;

            CountryCode  = country;
            Suffix       = matches[0].Groups[2].Value;
            return true;

        }

        private static Boolean AsTheRegexReadsIt(Regex Regex, String? Text, out Country? CountryCode, out String? OperatorSuffix, out String? Suffix)
        {

            CountryCode     = null;
            OperatorSuffix  = null;
            Suffix          = null;

            if (Text is null)
                return false;

            Text = Text.Trim();

            if (Text.IsNullOrEmpty())
                return false;

            var matches = Regex.Matches(Text);

            if (matches.Count != 1 || !OperatorIdAsTheRegexReadsIt(matches[0].Groups[1].Value, out CountryCode, out OperatorSuffix))
                return false;

            Suffix = matches[0].Groups[2].Value;
            return true;

        }

        #endregion

        #region (private static) Texts()

        /// <summary>
        /// Valid identifications, each of them changed at every position, and random texts; always the same ones.
        /// </summary>
        private static IEnumerable<String> Texts()
        {

            var random = new Random(4711);

            String Randomly(Int32 Length)
            {
                var text = new StringBuilder(Length);
                for (var index = 0; index < Length; index++)
                    text.Append(Alphabet[random.Next(Alphabet.Length)]);
                return text.ToString();
            }

            var valid = new List<String> {
                            "DE*GEF", "DEGEF", "de*gef", "DE*GE", "DE**GEF", "D*EGEF", "XX*GEF", "\u0131T*GEF", "DE*GE\u017F",
                            " DE*GEF ", "\tDE*GEF\u00A0", "DE*GEF*", "*DE*GEF"
                        };

            foreach (var marker in new[] { "P", "S", "E" })
            {
                valid.Add($"DE*GEF*{marker}1");
                valid.Add($"DEGEF{marker}1");
                valid.Add($"DE*GEF{marker}1");
                valid.Add($"DEGEF*{marker}1");
                valid.Add($"de*gef*{marker.ToLowerInvariant()}1");
                valid.Add($"de*gef*{marker}a*b*c");
                valid.Add($"DE*GEF*{marker}*1");
                valid.Add($"DE*GEF*{marker}1*");
                valid.Add($"DE*GEF*{marker}{new String('1', 29)}");
                valid.Add($"DE*GEF*{marker}{new String('1', 30)}");
                valid.Add($"DE*GEF*{marker}{new String('1', 31)}");
                valid.Add($"DE*GEF*{marker}");
                valid.Add($"DE*GEF*{marker}{marker}");
                valid.Add($"DE**GEF*{marker}1");
                valid.Add($"DE*GEF**{marker}1");
                valid.Add($"D1*GEF*{marker}1");
                valid.Add($"DE*G-F*{marker}1");
                valid.Add($"DE*GEF*{marker}1\u0131");
                valid.Add($" DE*GEF*{marker}1 ");
                valid.Add($"\u0131T*GEF*{marker}1");
                valid.Add($"DE*GEF*{marker}\u212A1");
            }

            foreach (var text in valid)
            {

                yield return text;

                for (var position = 0; position < text.Length; position++)
                {
                    yield return text.Remove(position, 1);
                    foreach (var character in Alphabet)
                    {
                        yield return text[..position] + character + text[(position + 1)..];
                        yield return text.Insert(position, character.ToString());
                    }
                }

            }

            for (var index = 0; index < 200_000; index++)
                yield return Randomly(random.Next(0, 16));

            foreach (var marker in new[] { "P", "S", "E" })
                for (var index = 0; index < 50_000; index++)
                    yield return Randomly(random.Next(0, 3)) + "DE*GEF" + Randomly(random.Next(0, 3)) + marker + Randomly(random.Next(0, 34));

        }

        #endregion


        #region Operator_identifications_are_read_as_their_regular_expression_reads_them()

        [Test]
        public void Operator_identifications_are_read_as_their_regular_expression_reads_them()
        {

            var differences = new List<String>();

            foreach (var text in Texts())
            {

                var expected  = OperatorIdAsTheRegexReadsIt(text, out var countryCode, out var suffix);
                var actual    = ChargingStationOperator_Id.TryParse(text, out var operatorId);

                if (actual != expected || (actual && (operatorId.CountryCode != countryCode || operatorId.Suffix != suffix)))
                    differences.Add(text);

            }

            Assert.That(differences, Is.Empty);

        }

        #endregion

        #region Charging_pool_station_and_EVSE_identifications_are_read_as_their_regular_expressions_read_them()

        [Test]
        public void Charging_pool_station_and_EVSE_identifications_are_read_as_their_regular_expressions_read_them()
        {

            var differences = new List<String>();
            var valid       = 0;

            foreach (var text in Texts())
            {

                var pool     = AsTheRegexReadsIt(ChargingPool_Id.   ChargingPoolId_RegEx,    text, out var poolCountry,    out var poolOperator,    out var poolSuffix);
                var station  = AsTheRegexReadsIt(ChargingStation_Id.ChargingStationId_RegEx, text, out var stationCountry, out var stationOperator, out var stationSuffix);
                var evse     = AsTheRegexReadsIt(EVSE_Id.           EVSEId_RegEx,            text, out var evseCountry,    out var evseOperator,    out var evseSuffix);

                if (ChargingPool_Id.TryParse(text, out var poolId) != pool ||
                    (pool && (poolId.OperatorId.CountryCode != poolCountry || poolId.OperatorId.Suffix != poolOperator || poolId.Suffix != poolSuffix)))
                    differences.Add("pool: " + text);

                if (ChargingStation_Id.TryParse(text, out var stationId) != station ||
                    (station && (stationId.OperatorId.CountryCode != stationCountry || stationId.OperatorId.Suffix != stationOperator || stationId.Suffix != stationSuffix)))
                    differences.Add("station: " + text);

                if (EVSE_Id.TryParse(text, out var evseId) != evse ||
                    (evse && (evseId.OperatorId.CountryCode != evseCountry || evseId.OperatorId.Suffix != evseOperator || evseId.Suffix != evseSuffix)))
                    differences.Add("EVSE: " + text);

                if (pool || station || evse)
                    valid++;

            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(differences,  Is.Empty);
                Assert.That(valid,        Is.GreaterThan(1000), "Enough of the texts are valid.");
            }

        }

        #endregion

    }

}

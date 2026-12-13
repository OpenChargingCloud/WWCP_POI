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

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The syntax of the identifications of charging station operators, charging pools, charging stations and EVSEs, read
    /// without a regular expression: exactly what ChargingStationOperatorId_RegEx, ChargingPoolId_RegEx,
    /// ChargingStationId_RegEx and EVSEId_RegEx match, and the groups they capture. A regular expression allocates a match,
    /// its groups and their texts for every identification, and a roaming network read from its JSON has many of them.
    /// </summary>
    internal static class InfrastructureIdSyntax
    {

        #region TrySplitOperatorId(Text, out CountryCode, out Suffix)

        /// <summary>
        /// Split the given text, trimmed and in upper case, as ^([A-Z]{2})\*?([A-Z0-9]{3})\z does: into its country code
        /// and its suffix.
        /// </summary>
        /// <param name="Text">The trimmed text of the identification, in upper case (ToUpperInvariant).</param>
        /// <param name="CountryCode">The two letters of its country code.</param>
        /// <param name="Suffix">Its suffix of three letters or digits.</param>
        public static Boolean TrySplitOperatorId(String                           Text,
                                                 [NotNullWhen(true)] out String?  CountryCode,
                                                 [NotNullWhen(true)] out String?  Suffix)
        {

            CountryCode  = null;
            Suffix       = null;

            var length   = Text.Length;
            var start    = length == 6 ? 3 : 2;

            if (length is not (5 or 6)                     ||
                !Char.IsAsciiLetterUpper(Text[0])          ||
                !Char.IsAsciiLetterUpper(Text[1])          ||
                (length == 6 && Text[2] != '*'))
            {
                return false;
            }

            for (var index = start; index < length; index++)
                if (!Char.IsAsciiLetterUpper(Text[index]) && !Char.IsAsciiDigit(Text[index]))
                    return false;

            CountryCode  = Text[..2];
            Suffix       = Text[start..];
            return true;

        }

        #endregion

        #region TrySplit(Text, Marker, out OperatorId, out Suffix)

        /// <summary>
        /// Split the given trimmed text as ^([A-Za-z]{2}\*?[A-Za-z0-9]{3})\*?M([A-Za-z0-9][A-Za-z0-9\*]{0,29})\z does, M being
        /// the given marker: into the text of its charging station operator identification and its suffix. Each part of it
        /// can be read in one way only: no backtracking can match it otherwise.
        /// </summary>
        /// <param name="Text">The trimmed text of the identification.</param>
        /// <param name="Marker">The letter between the operator and the suffix: P, S or E.</param>
        /// <param name="OperatorId">The text of its charging station operator identification, with its optional '*'.</param>
        /// <param name="Suffix">Its suffix.</param>
        public static Boolean TrySplit(String                           Text,
                                       Char                             Marker,
                                       [NotNullWhen(true)] out String?  OperatorId,
                                       [NotNullWhen(true)] out String?  Suffix)
        {

            OperatorId  = null;
            Suffix      = null;

            var length  = Text.Length;

            if (length < 2 || !Char.IsAsciiLetter(Text[0]) || !Char.IsAsciiLetter(Text[1]))
                return false;

            var index = 2;

            if (index < length && Text[index] == '*')
                index++;

            for (var digit = 0; digit < 3; digit++, index++)
                if (index >= length || !Char.IsAsciiLetterOrDigit(Text[index]))
                    return false;

            var operatorEnd = index;

            if (index < length && Text[index] == '*')
                index++;

            if (index >= length || Text[index] != Marker)
                return false;

            var suffixStart = ++index;
            var suffixLength = length - suffixStart;

            if (suffixLength is < 1 or > 30 || !Char.IsAsciiLetterOrDigit(Text[suffixStart]))
                return false;

            for (index = suffixStart + 1; index < length; index++)
                if (!Char.IsAsciiLetterOrDigit(Text[index]) && Text[index] != '*')
                    return false;

            OperatorId  = Text[..operatorEnd];
            Suffix      = Text[suffixStart..];
            return true;

        }

        #endregion

    }

}

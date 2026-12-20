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

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Extension methods for calibration laboratory identifications.
    /// </summary>
    public static class CalibrationLaboratoryIdExtensions
    {

        /// <summary>
        /// Indicates whether this calibration laboratory identification is null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryId">A calibration laboratory identification.</param>
        public static Boolean IsNullOrEmpty(this CalibrationLaboratory_Id? CalibrationLaboratoryId)
            => !CalibrationLaboratoryId.HasValue || CalibrationLaboratoryId.Value.IsNullOrEmpty;

        /// <summary>
        /// Indicates whether this calibration laboratory identification is NOT null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryId">A calibration laboratory identification.</param>
        public static Boolean IsNotNullOrEmpty(this CalibrationLaboratory_Id? CalibrationLaboratoryId)
            => CalibrationLaboratoryId.HasValue && CalibrationLaboratoryId.Value.IsNotNullOrEmpty;

    }


    /// <summary>
    /// The unique identification of a calibration laboratory, trimmed, as given, and compared without case as
    /// OrdinalIgnoreCase compares, as every identification is (SPECIFICATION.md 2, 4.1).
    /// </summary>
    public readonly struct CalibrationLaboratory_Id : IId<CalibrationLaboratory_Id>
    {

        #region Data

        /// <summary>
        /// The internal identification.
        /// </summary>
        private readonly String InternalId;

        #endregion

        #region Properties

        /// <summary>
        /// Indicates whether this calibration laboratory identification is null or empty.
        /// </summary>
        public Boolean IsNullOrEmpty
            => InternalId.IsNullOrEmpty();

        /// <summary>
        /// Indicates whether this calibration laboratory identification is NOT null or empty.
        /// </summary>
        public Boolean IsNotNullOrEmpty
            => InternalId.IsNotNullOrEmpty();

        /// <summary>
        /// The length of the calibration laboratory identification.
        /// </summary>
        public UInt64 Length
            => (UInt64) (InternalId?.Length ?? 0);

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new calibration laboratory identification based on the given text.
        /// </summary>
        /// <param name="Text">The text representation of a calibration laboratory identification.</param>
        private CalibrationLaboratory_Id(String Text)
        {
            this.InternalId = Text;
        }

        #endregion


        #region (static) NewRandom(Length = 50)

        /// <summary>
        /// Create a new random calibration laboratory identification.
        /// </summary>
        /// <param name="Length">The expected length of the calibration laboratory identification.</param>
        public static CalibrationLaboratory_Id NewRandom(Byte Length = 50)

            => new(RandomExtensions.RandomString(Length));

        #endregion

        #region (static) Parse   (Text)

        /// <summary>
        /// Parse the given text as a calibration laboratory identification.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory identification.</param>
        public static CalibrationLaboratory_Id Parse(String Text)
        {

            if (TryParse(Text, out var calibrationLaboratoryId))
                return calibrationLaboratoryId;

            throw new ArgumentException($"Invalid text representation of a calibration laboratory identification: '{Text}'!",
                                        nameof(Text));

        }

        #endregion

        #region (static) TryParse(Text)

        /// <summary>
        /// Try to parse the given text as a calibration laboratory identification.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory identification.</param>
        public static CalibrationLaboratory_Id? TryParse(String Text)
        {

            if (TryParse(Text, out var calibrationLaboratoryId))
                return calibrationLaboratoryId;

            return null;

        }

        #endregion

        #region (static) TryParse(Text, out CalibrationLaboratoryId)

        /// <summary>
        /// Try to parse the given text as a calibration laboratory identification.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId">The parsed calibration laboratory identification.</param>
        public static Boolean TryParse(String Text, out CalibrationLaboratory_Id CalibrationLaboratoryId)
        {

            Text = Text.Trim();

            if (Text.IsNotNullOrEmpty())
            {
                try
                {
                    CalibrationLaboratoryId = new CalibrationLaboratory_Id(Text);
                    return true;
                }
                catch
                { }
            }

            CalibrationLaboratoryId = default;
            return false;

        }

        #endregion

        #region Clone()

        /// <summary>
        /// Clone this calibration laboratory identification.
        /// </summary>
        public CalibrationLaboratory_Id Clone()

            => new (
                   InternalId.CloneString()
               );

        #endregion


        #region Operator overloading

        #region Operator == (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications for equality.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator == (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                           CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => CalibrationLaboratoryId1.Equals(CalibrationLaboratoryId2);

        #endregion

        #region Operator != (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications for inequality.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>False if both match; True otherwise.</returns>
        public static Boolean operator != (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                           CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => !CalibrationLaboratoryId1.Equals(CalibrationLaboratoryId2);

        #endregion

        #region Operator <  (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator < (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                          CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => CalibrationLaboratoryId1.CompareTo(CalibrationLaboratoryId2) < 0;

        #endregion

        #region Operator <= (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator <= (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                           CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => CalibrationLaboratoryId1.CompareTo(CalibrationLaboratoryId2) <= 0;

        #endregion

        #region Operator >  (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator > (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                          CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => CalibrationLaboratoryId1.CompareTo(CalibrationLaboratoryId2) > 0;

        #endregion

        #region Operator >= (CalibrationLaboratoryId1, CalibrationLaboratoryId2)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="CalibrationLaboratoryId1">A calibration laboratory identification.</param>
        /// <param name="CalibrationLaboratoryId2">Another calibration laboratory identification.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator >= (CalibrationLaboratory_Id CalibrationLaboratoryId1,
                                           CalibrationLaboratory_Id CalibrationLaboratoryId2)

            => CalibrationLaboratoryId1.CompareTo(CalibrationLaboratoryId2) >= 0;

        #endregion

        #endregion

        #region IComparable<CalibrationLaboratoryId> Members

        #region CompareTo(Object)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="Object">A calibration laboratory identification to compare with.</param>
        public Int32 CompareTo(Object? Object)

            => Object is CalibrationLaboratory_Id calibrationLaboratoryId
                   ? CompareTo(calibrationLaboratoryId)
                   : throw new ArgumentException("The given object is not a calibration laboratory identification!",
                                                 nameof(Object));

        #endregion

        #region CompareTo(CalibrationLaboratoryId)

        /// <summary>
        /// Compares two calibration laboratory identifications.
        /// </summary>
        /// <param name="CalibrationLaboratoryId">A calibration laboratory identification to compare with.</param>
        public Int32 CompareTo(CalibrationLaboratory_Id CalibrationLaboratoryId)

            => String.Compare(InternalId,
                              CalibrationLaboratoryId.InternalId,
                              StringComparison.OrdinalIgnoreCase);

        #endregion

        #endregion

        #region IEquatable<CalibrationLaboratoryId> Members

        #region Equals(Object)

        /// <summary>
        /// Compares two calibration laboratory identifications for equality.
        /// </summary>
        /// <param name="Object">A calibration laboratory identification to compare with.</param>
        public override Boolean Equals(Object? Object)

            => Object is CalibrationLaboratory_Id calibrationLaboratoryId &&
                   Equals(calibrationLaboratoryId);

        #endregion

        #region Equals(CalibrationLaboratoryId)

        /// <summary>
        /// Compares two calibration laboratory identifications for equality.
        /// </summary>
        /// <param name="CalibrationLaboratoryId">A calibration laboratory identification to compare with.</param>
        public Boolean Equals(CalibrationLaboratory_Id CalibrationLaboratoryId)

            => String.Equals(InternalId,
                             CalibrationLaboratoryId.InternalId,
                             StringComparison.OrdinalIgnoreCase);

        #endregion

        #endregion

        #region (override) GetHashCode()

        /// <summary>
        /// Return the hash code of this object.
        /// </summary>
        public override Int32 GetHashCode()

            => InternalId is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(InternalId);

        #endregion

        #region (override) ToString()

        /// <summary>
        /// Return a text representation of this object.
        /// </summary>
        public override String ToString()

            => InternalId ?? "";

        #endregion

    }

}

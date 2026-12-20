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
    /// Extension methods for calibration laboratory status typess.
    /// </summary>
    public static class CalibrationLaboratoryStatusTypesExtensions
    {

        /// <summary>
        /// Indicates whether this calibration laboratory status type is null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType">A calibration laboratory status type.</param>
        public static Boolean IsNullOrEmpty(this CalibrationLaboratoryStatusType? CalibrationLaboratoryStatusType)
            => !CalibrationLaboratoryStatusType.HasValue || CalibrationLaboratoryStatusType.Value.IsNullOrEmpty;

        /// <summary>
        /// Indicates whether this calibration laboratory status type is null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType">A calibration laboratory status type.</param>
        public static Boolean IsNotNullOrEmpty(this CalibrationLaboratoryStatusType? CalibrationLaboratoryStatusType)
            => CalibrationLaboratoryStatusType.HasValue && CalibrationLaboratoryStatusType.Value.IsNotNullOrEmpty;

    }


    /// <summary>
    /// The status type of a calibration laboratory.
    /// </summary>
    public readonly struct CalibrationLaboratoryStatusType : IId,
                                                               IEquatable<CalibrationLaboratoryStatusType>,
                                                               IComparable<CalibrationLaboratoryStatusType>
    {

        #region Data

        /// <summary>
        /// The internal identification.
        /// </summary>
        private readonly String InternalId;

        #endregion

        #region Properties

        /// <summary>
        /// Indicates whether this identification is null or empty.
        /// </summary>
        public Boolean IsNullOrEmpty
            => InternalId.IsNullOrEmpty();

        /// <summary>
        /// Indicates whether this identification is NOT null or empty.
        /// </summary>
        public Boolean IsNotNullOrEmpty
            => InternalId.IsNotNullOrEmpty();

        /// <summary>
        /// The length of the calibration laboratory status.
        /// </summary>
        public UInt64 Length
            => (UInt64) (InternalId?.Length ?? 0);

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new calibration laboratory status types based on the given string.
        /// </summary>
        private CalibrationLaboratoryStatusType(String Text)
        {
            InternalId = Text;
        }

        #endregion


        #region (static) Parse   (Text)

        /// <summary>
        /// Parse the given string as a calibration laboratory status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory status type.</param>
        public static CalibrationLaboratoryStatusType Parse(String Text)
        {

            if (TryParse(Text, out CalibrationLaboratoryStatusType chargingStationManufacturerStatusTypes))
                return chargingStationManufacturerStatusTypes;

            throw new ArgumentException($"Invalid text representation of a calibration laboratory status type: '" + Text + "'!",
                                        nameof(Text));

        }

        #endregion

        #region (static) TryParse(Text)

        /// <summary>
        /// Try to parse the given string as a calibration laboratory status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory status type.</param>
        public static CalibrationLaboratoryStatusType? TryParse(String Text)
        {

            if (TryParse(Text, out CalibrationLaboratoryStatusType chargingStationManufacturerStatusTypes))
                return chargingStationManufacturerStatusTypes;

            return null;

        }

        #endregion

        #region (static) TryParse(Text, out CalibrationLaboratoryStatusType)

        /// <summary>
        /// Parse the given string as a calibration laboratory status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType">The parsed calibration laboratory status type.</param>
        public static Boolean TryParse(String Text, out CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType)
        {

            Text = Text.Trim();

            if (Text.IsNotNullOrEmpty())
            {
                try
                {
                    CalibrationLaboratoryStatusType = new CalibrationLaboratoryStatusType(Text);
                    return true;
                }
                catch
                { }
            }

            CalibrationLaboratoryStatusType = default;
            return false;

        }

        #endregion

        #region Clone()

        /// <summary>
        /// Clone this calibration laboratory status type.
        /// </summary>
        public CalibrationLaboratoryStatusType Clone()

            => new (
                   InternalId.CloneString()
               );

        #endregion


        #region Static members

        /// <summary>
        /// Unknown status of the calibration laboratory.
        /// </summary>
        public static CalibrationLaboratoryStatusType  Unknown             { get; }
            = new ("unknown");

        /// <summary>
        /// Unclear status of the calibration laboratory.
        /// </summary>
        public static CalibrationLaboratoryStatusType  Unspecified         { get; }
            = new ("unspecified");

        /// <summary>
        /// Currently no communication with the calibration laboratory is possible.
        /// </summary>
        public static CalibrationLaboratoryStatusType  Offline             { get; }
            = new ("offline");

        /// <summary>
        /// The calibration laboratory is being deployed, not fully operational yet.
        /// </summary>
        public static CalibrationLaboratoryStatusType  InDeployment        { get; }
            = new ("inDeployment");

        /// <summary>
        /// The calibration laboratory is available.
        /// </summary>
        public static CalibrationLaboratoryStatusType  Available           { get; }
            = new ("available");

        /// <summary>
        /// An error occurred within the calibration laboratory.
        /// </summary>
        public static CalibrationLaboratoryStatusType  Error               { get; }
            = new ("error");

        #endregion


        #region Operator overloading

        #region Operator == (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator == (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                           CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => CalibrationLaboratoryStatusType1.Equals(CalibrationLaboratoryStatusType2);

        #endregion

        #region Operator != (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>False if both match; True otherwise.</returns>
        public static Boolean operator != (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                           CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => !CalibrationLaboratoryStatusType1.Equals(CalibrationLaboratoryStatusType2);

        #endregion

        #region Operator <  (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator < (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                          CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => CalibrationLaboratoryStatusType1.CompareTo(CalibrationLaboratoryStatusType2) < 0;

        #endregion

        #region Operator <= (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator <= (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                           CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => CalibrationLaboratoryStatusType1.CompareTo(CalibrationLaboratoryStatusType2) <= 0;

        #endregion

        #region Operator >  (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator > (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                          CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => CalibrationLaboratoryStatusType1.CompareTo(CalibrationLaboratoryStatusType2) > 0;

        #endregion

        #region Operator >= (CalibrationLaboratoryStatusType1, CalibrationLaboratoryStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType1">A calibration laboratory status type.</param>
        /// <param name="CalibrationLaboratoryStatusType2">Another calibration laboratory status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator >= (CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType1,
                                           CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType2)

            => CalibrationLaboratoryStatusType1.CompareTo(CalibrationLaboratoryStatusType2) >= 0;

        #endregion

        #endregion

        #region IComparable<CalibrationLaboratoryStatusTypes> Members

        #region CompareTo(Object)

        /// <summary>
        /// Compares two calibration laboratory status types.
        /// </summary>
        /// <param name="Object">A calibration laboratory status type to compare with.</param>
        public Int32 CompareTo(Object? Object)

            => Object is CalibrationLaboratoryStatusType chargingStationManufacturerStatusTypes
                   ? CompareTo(chargingStationManufacturerStatusTypes)
                   : throw new ArgumentException("The given object is not a calibration laboratory status type!",
                                                 nameof(Object));

        #endregion

        #region CompareTo(CalibrationLaboratoryStatusType)

        /// <summary>
        /// Compares two calibration laboratory status types.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType">A calibration laboratory status type to compare with.</param>
        public Int32 CompareTo(CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType)

            => String.Compare(InternalId,
                              CalibrationLaboratoryStatusType.InternalId,
                              StringComparison.OrdinalIgnoreCase);

        #endregion

        #endregion

        #region IEquatable<CalibrationLaboratoryStatusTypes> Members

        #region Equals(Object)

        /// <summary>
        /// Compares two calibration laboratory status types for equality.
        /// </summary>
        /// <param name="Object">A calibration laboratory status type to compare with.</param>
        public override Boolean Equals(Object? Object)

            => Object is CalibrationLaboratoryStatusType chargingStationManufacturerStatusTypes &&
                   Equals(chargingStationManufacturerStatusTypes);

        #endregion

        #region Equals(CalibrationLaboratoryStatusType)

        /// <summary>
        /// Compares two calibration laboratory status types for equality.
        /// </summary>
        /// <param name="CalibrationLaboratoryStatusType">A calibration laboratory status type to compare with.</param>
        public Boolean Equals(CalibrationLaboratoryStatusType CalibrationLaboratoryStatusType)

            => String.Equals(InternalId,
                             CalibrationLaboratoryStatusType.InternalId,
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

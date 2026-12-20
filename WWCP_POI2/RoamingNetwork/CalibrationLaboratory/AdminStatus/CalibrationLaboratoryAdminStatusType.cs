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
    /// Extension methods for calibration laboratory admin status types.
    /// </summary>
    public static class CalibrationLaboratoryAdminStatusTypesExtensions
    {

        /// <summary>
        /// Indicates whether this calibration laboratory admin status type is null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType">A calibration laboratory admin status type.</param>
        public static Boolean IsNullOrEmpty(this CalibrationLaboratoryAdminStatusType? CalibrationLaboratoryAdminStatusType)
            => !CalibrationLaboratoryAdminStatusType.HasValue || CalibrationLaboratoryAdminStatusType.Value.IsNullOrEmpty;

        /// <summary>
        /// Indicates whether this calibration laboratory admin status type is null or empty.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType">A calibration laboratory admin status type.</param>
        public static Boolean IsNotNullOrEmpty(this CalibrationLaboratoryAdminStatusType? CalibrationLaboratoryAdminStatusType)
            => CalibrationLaboratoryAdminStatusType.HasValue && CalibrationLaboratoryAdminStatusType.Value.IsNotNullOrEmpty;

    }


    /// <summary>
    /// The admin status of a calibration laboratory.
    /// </summary>
    public readonly struct CalibrationLaboratoryAdminStatusType : IId,
                                                                        IEquatable<CalibrationLaboratoryAdminStatusType>,
                                                                        IComparable<CalibrationLaboratoryAdminStatusType>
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
        /// The length of the calibration laboratory admin status.
        /// </summary>
        public UInt64 Length
            => (UInt64) (InternalId?.Length ?? 0);

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a new calibration laboratory admin status type based on the given string.
        /// </summary>
        private CalibrationLaboratoryAdminStatusType(String Text)
        {
            InternalId = Text;
        }

        #endregion


        #region (static) Parse   (Text)

        /// <summary>
        /// Parse the given string as a calibration laboratory admin status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory admin status type.</param>
        public static CalibrationLaboratoryAdminStatusType Parse(String Text)
        {

            if (TryParse(Text, out CalibrationLaboratoryAdminStatusType chargingStationManufacturerAdminStatusTypes))
                return chargingStationManufacturerAdminStatusTypes;

            throw new ArgumentException($"Invalid text representation of a calibration laboratory admin status type: '" + Text + "'!",
                                        nameof(Text));

        }

        #endregion

        #region (static) TryParse(Text)

        /// <summary>
        /// Try to parse the given string as a calibration laboratory admin status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory admin status type.</param>
        public static CalibrationLaboratoryAdminStatusType? TryParse(String Text)
        {

            if (TryParse(Text, out CalibrationLaboratoryAdminStatusType chargingStationManufacturerAdminStatusTypes))
                return chargingStationManufacturerAdminStatusTypes;

            return null;

        }

        #endregion

        #region (static) TryParse(Text, out CalibrationLaboratoryAdminStatusType)

        /// <summary>
        /// Parse the given string as a calibration laboratory admin status type.
        /// </summary>
        /// <param name="Text">A text representation of a calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType">The parsed calibration laboratory admin status type.</param>
        public static Boolean TryParse(String Text, out CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType)
        {

            Text = Text.Trim();

            if (Text.IsNotNullOrEmpty())
            {
                try
                {
                    CalibrationLaboratoryAdminStatusType = new CalibrationLaboratoryAdminStatusType(Text);
                    return true;
                }
                catch
                { }
            }

            CalibrationLaboratoryAdminStatusType = default;
            return false;

        }

        #endregion

        #region Clone()

        /// <summary>
        /// Clone this calibration laboratory admin status type.
        /// </summary>
        public CalibrationLaboratoryAdminStatusType Clone()

            => new (
                   InternalId.CloneString()
               );

        #endregion


        #region Static members

        /// <summary>
        /// Unknown admin status of the calibration laboratory.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  Unknown             { get; }
            = new ("unknown");

        /// <summary>
        /// Unclear status of the calibration laboratory.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  Unspecified         { get; }
            = new ("unspecified");

        /// <summary>
        /// The calibration laboratory is planned for the future.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  Planned             { get; }
            = new ("planned");

        /// <summary>
        /// The calibration laboratory is being deployed, not fully operational yet.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  InDeployment        { get; }
            = new ("inDeployment");

        /// <summary>
        /// The calibration laboratory is operational.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  Operational         { get; }
            = new ("operational");

        /// <summary>
        /// The calibration laboratory is for internal use only, e.g. for tests.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  InternalUse         { get; }
            = new ("internalUse");

        /// <summary>
        /// The calibration laboratory is under maintenance.
        /// </summary>
        public static CalibrationLaboratoryAdminStatusType  OutOfService        { get; }
            = new ("outOfService");

        #endregion


        #region Operator overloading

        #region Operator == (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator == (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                           CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => CalibrationLaboratoryAdminStatusType1.Equals(CalibrationLaboratoryAdminStatusType2);

        #endregion

        #region Operator != (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>False if both match; True otherwise.</returns>
        public static Boolean operator != (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                           CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => !CalibrationLaboratoryAdminStatusType1.Equals(CalibrationLaboratoryAdminStatusType2);

        #endregion

        #region Operator <  (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator < (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                          CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => CalibrationLaboratoryAdminStatusType1.CompareTo(CalibrationLaboratoryAdminStatusType2) < 0;

        #endregion

        #region Operator <= (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator <= (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                           CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => CalibrationLaboratoryAdminStatusType1.CompareTo(CalibrationLaboratoryAdminStatusType2) <= 0;

        #endregion

        #region Operator >  (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator > (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                          CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => CalibrationLaboratoryAdminStatusType1.CompareTo(CalibrationLaboratoryAdminStatusType2) > 0;

        #endregion

        #region Operator >= (CalibrationLaboratoryAdminStatusType1, CalibrationLaboratoryAdminStatusType2)

        /// <summary>
        /// Compares two instances of this object.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType1">A calibration laboratory admin status type.</param>
        /// <param name="CalibrationLaboratoryAdminStatusType2">Another calibration laboratory admin status type.</param>
        /// <returns>True if both match; False otherwise.</returns>
        public static Boolean operator >= (CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType1,
                                           CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType2)

            => CalibrationLaboratoryAdminStatusType1.CompareTo(CalibrationLaboratoryAdminStatusType2) >= 0;

        #endregion

        #endregion

        #region IComparable<CalibrationLaboratoryAdminStatusTypes> Members

        #region CompareTo(Object)

        /// <summary>
        /// Compares two calibration laboratory admin status types.
        /// </summary>
        /// <param name="Object">A calibration laboratory admin status type to compare with.</param>
        public Int32 CompareTo(Object? Object)

            => Object is CalibrationLaboratoryAdminStatusType chargingStationManufacturerAdminStatusTypes
                   ? CompareTo(chargingStationManufacturerAdminStatusTypes)
                   : throw new ArgumentException("The given object is not a calibration laboratory admin status type!",
                                                 nameof(Object));

        #endregion

        #region CompareTo(CalibrationLaboratoryAdminStatusType)

        /// <summary>
        /// Compares two calibration laboratory admin status types.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType">A calibration laboratory admin status type to compare with.</param>
        public Int32 CompareTo(CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType)

            => String.Compare(InternalId,
                              CalibrationLaboratoryAdminStatusType.InternalId,
                              StringComparison.OrdinalIgnoreCase);

        #endregion

        #endregion

        #region IEquatable<CalibrationLaboratoryAdminStatusTypes> Members

        #region Equals(Object)

        /// <summary>
        /// Compares two calibration laboratory admin status types for equality.
        /// </summary>
        /// <param name="Object">A calibration laboratory admin status type to compare with.</param>
        public override Boolean Equals(Object? Object)

            => Object is CalibrationLaboratoryAdminStatusType chargingStationManufacturerAdminStatusTypes &&
                   Equals(chargingStationManufacturerAdminStatusTypes);

        #endregion

        #region Equals(CalibrationLaboratoryAdminStatusType)

        /// <summary>
        /// Compares two calibration laboratory admin status types for equality.
        /// </summary>
        /// <param name="CalibrationLaboratoryAdminStatusType">A calibration laboratory admin status type to compare with.</param>
        public Boolean Equals(CalibrationLaboratoryAdminStatusType CalibrationLaboratoryAdminStatusType)

            => String.Equals(InternalId,
                             CalibrationLaboratoryAdminStatusType.InternalId,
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

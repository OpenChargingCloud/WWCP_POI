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

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Math.EC.Rfc8032;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The composite ML-DSA public keys of RFC 10073 a measurement public key may be: an ML-DSA key and a traditional
    /// key of one profile, as one key of one SubjectPublicKeyInfo, identified by the SHA-256 of its DER. BouncyCastle
    /// knows no composite keys, so the SubjectPublicKeyInfo is read here, as WWCP_POI.TS reads it. Its components are
    /// never used on their own.
    /// </summary>
    public static class CompositeMeasurementKeys
    {

        #region (record) Profile

        /// <summary>
        /// A profile of RFC 10073: its object identifier, its name, the length of its ML-DSA public key and its
        /// traditional curve.
        /// </summary>
        /// <param name="OID">The object identifier of the profile.</param>
        /// <param name="Name">The name of the profile, its algorithm.</param>
        /// <param name="MLDSABytes">The length of the ML-DSA public key.</param>
        /// <param name="Curve">The traditional curve: "Ed25519", "P384" or "Ed448".</param>
        public sealed record Profile(String  OID,
                                     String  Name,
                                     Int32   MLDSABytes,
                                     String  Curve)
        {

            /// <summary>
            /// The length of the traditional public key: 32 bytes of Ed25519, an uncompressed P-384 point of
            /// 97 bytes, 57 bytes of Ed448.
            /// </summary>
            public Int32 TraditionalBytes
                => Curve switch {
                       "P384"   => 97,
                       "Ed448"  => 57,
                       _        => 32
                   };

        }

        #endregion

        #region Data

        /// <summary>
        /// The profiles of RFC 10073 a measurement public key may be.
        /// </summary>
        public static readonly IReadOnlyList<Profile> Profiles = [
            new ("1.3.6.1.5.5.7.6.39", "MLDSA44-Ed25519-SHA512",    1312, "Ed25519"),
            new ("1.3.6.1.5.5.7.6.46", "MLDSA65-ECDSA-P384-SHA512", 1952, "P384"),
            new ("1.3.6.1.5.5.7.6.48", "MLDSA65-Ed25519-SHA512",    1952, "Ed25519"),
            new ("1.3.6.1.5.5.7.6.49", "MLDSA87-ECDSA-P384-SHA512", 2592, "P384"),
            new ("1.3.6.1.5.5.7.6.51", "MLDSA87-Ed448-SHAKE256",    2592, "Ed448")
        ];

        private static readonly FrozenDictionary<String, Profile> profilesByOID = Profiles.ToFrozenDictionary(profile => profile.OID);

        /// <summary>
        /// The refusal of a composite key with parameters or unused bits.
        /// </summary>
        public const String RequiresDER       = "Composite SPKI requires DER, absent parameters and zero unused bits";

        /// <summary>
        /// The refusal of a composite key of another length than the one of its profile.
        /// </summary>
        public const String InvalidLength     = "Invalid composite public key length";

        /// <summary>
        /// The refusal of a composite key whose ML-DSA key is all zero.
        /// </summary>
        public const String EmptyMLDSA        = "Empty ML-DSA component";

        #endregion


        #region TryGetProfile(OID, out Profile)

        /// <summary>
        /// Whether the given object identifier is the one of a composite profile, and which.
        /// </summary>
        /// <param name="OID">An object identifier of a public key algorithm.</param>
        /// <param name="Profile">The composite profile.</param>
        public static Boolean TryGetProfile(String                             OID,
                                            [NotNullWhen(true)] out Profile?  Profile)

            => profilesByOID.TryGetValue(OID, out Profile);

        #endregion

        #region Check(SubjectPublicKeyInfo, Profile)

        /// <summary>
        /// Check the given SubjectPublicKeyInfo of a composite profile, as WWCP_POI.TS checks it, and return the name
        /// of its profile; refused with an ArgumentException in the words of WWCP_POI.TS.
        /// </summary>
        /// <param name="SubjectPublicKeyInfo">A DER read SubjectPublicKeyInfo of the profile.</param>
        /// <param name="Profile">The composite profile of its algorithm.</param>
        public static String Check(SubjectPublicKeyInfo  SubjectPublicKeyInfo,
                                   Profile               Profile)
        {

            if (SubjectPublicKeyInfo.Algorithm.Parameters is not null ||
                SubjectPublicKeyInfo.PublicKey.PadBits    != 0)
            {
                throw new ArgumentException(RequiresDER);
            }

            var bytes = SubjectPublicKeyInfo.PublicKey.GetOctets();

            if (bytes.Length != Profile.MLDSABytes + Profile.TraditionalBytes)
                throw new ArgumentException(InvalidLength);

            // FIPS 204 pkEncode packs rho and ten-bit coefficients without padding: every bit is significant,
            // and an empty placeholder is refused.
            if (!bytes.AsSpan(0, Profile.MLDSABytes).ContainsAnyExcept((Byte) 0))
                throw new ArgumentException(EmptyMLDSA);

            if (!IsValidTraditionalKey(Profile.Curve, bytes.AsSpan(Profile.MLDSABytes).ToArray()))
                throw new ArgumentException($"Invalid {Profile.Curve} component");

            return Profile.Name;

        }

        #endregion

        #region (private static) IsValidTraditionalKey(Curve, Bytes)

        /// <summary>
        /// Whether the given traditional key is an uncompressed P-384 point on its curve, or a canonical Edwards point
        /// of prime order, not the neutral element.
        /// </summary>
        private static Boolean IsValidTraditionalKey(String  Curve,
                                                     Byte[]  Bytes)
        {

            try
            {

                if (Curve == "P384")
                {

                    if (Bytes[0] != 0x04)
                        return false;

                    var point = SecNamedCurves.GetByOid(SecObjectIdentifiers.SecP384r1).Curve.DecodePoint(Bytes);

                    return !point.IsInfinity && point.IsValid();

                }

                // The neutral element (0, 1) is written as y = 1, the sign of x clear.
                var neutral = new Byte[Bytes.Length];
                neutral[0]  = 0x01;

                if (Bytes.AsSpan().SequenceEqual(neutral))
                    return false;

                return Curve == "Ed25519"
                           ? Ed25519.ValidatePublicKeyFull(Bytes, 0)
                           : Ed448.  ValidatePublicKeyFull(Bytes, 0);

            }
            catch
            {
                return false;
            }

        }

        #endregion

    }

}

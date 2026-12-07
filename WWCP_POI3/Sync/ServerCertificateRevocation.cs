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

using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// What the clients of WWCP_POI ask of a server reached over TLS when their caller gives them no check of its own:
    /// its certificate trusted by this machine, as the handshake asks, and not revoked, which the handshake does not ask.
    /// Revocation is asked online for at most <see cref="RevocationWait"/>; what is revoked is refused, what could not be
    /// asked in time is not held against the server, so a CA whose OCSP responder or CRL is out of reach does not cut the
    /// server off.
    /// </summary>
    public static class ServerCertificateRevocation
    {

        #region Data

        /// <summary>
        /// How long the revocation of a certificate is asked for at most: 3 seconds.
        /// </summary>
        public static readonly TimeSpan RevocationWait = TimeSpan.FromSeconds(3);

        #endregion


        #region Validate(Sender, Certificate, Chain, PolicyErrors)

        /// <summary>
        /// Whether to go ahead with the certificate a server showed: a <see cref="RemoteCertificateValidationCallback"/>,
        /// e.g. of <see cref="SslClientAuthenticationOptions"/> or <see cref="System.Net.WebSockets.ClientWebSocketOptions"/>.
        /// </summary>
        /// <param name="Sender">The TLS stream.</param>
        /// <param name="Certificate">The certificate of the server.</param>
        /// <param name="Chain">The chain this machine built for it.</param>
        /// <param name="PolicyErrors">What the handshake found wrong with it.</param>
        public static Boolean Validate(Object             Sender,
                                       X509Certificate?   Certificate,
                                       X509Chain?         Chain,
                                       SslPolicyErrors    PolicyErrors)

            => WhyRefused(Certificate, Chain, PolicyErrors) is null;

        #endregion

        #region WhyRefused(Certificate, Chain, PolicyErrors)

        /// <summary>
        /// Why the certificate a server showed is refused, as a sentence ends, or null where it is not.
        /// </summary>
        /// <param name="Certificate">The certificate of the server.</param>
        /// <param name="Chain">The chain this machine built for it.</param>
        /// <param name="PolicyErrors">What the handshake found wrong with it.</param>
        public static String? WhyRefused(X509Certificate?  Certificate,
                                         X509Chain?        Chain,
                                         SslPolicyErrors   PolicyErrors)
        {

            if (Certificate is null)
                return "the server sent no certificate";

            if (PolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                return "the certificate of the server is not for its name";

            if (PolicyErrors != SslPolicyErrors.None || Chain is null)
                return $"the certificate of the server is not to be trusted: {PolicyErrors}";

            var elements = Chain.ChainElements;

            // Nobody to ask about a certificate that is its own root.
            if (elements.Count < 2)
                return null;

            try
            {

                // Built again against the root the machine's chain ended at, which the machine trusted already.
                using var online = new X509Chain();

                online.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                online.ChainPolicy.CustomTrustStore.Add(elements[elements.Count - 1].Certificate);

                for (var i = 1; i < elements.Count - 1; i++)
                    online.ChainPolicy.ExtraStore.Add(elements[i].Certificate);

                online.ChainPolicy.RevocationMode       = X509RevocationMode.Online;
                online.ChainPolicy.UrlRetrievalTimeout  = RevocationWait;
                online.ChainPolicy.VerificationFlags   |= X509VerificationFlags.IgnoreEndRevocationUnknown                 |
                                                          X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown |
                                                          X509VerificationFlags.IgnoreRootRevocationUnknown;

                online.Build(elements[0].Certificate);

                return RevokedIn(online) is String revoked
                           ? $"the certificate of the server is not to be trusted: {revoked} is revoked"
                           : null;

            }
            catch
            {
                // Not asked is not revoked.
                return null;
            }

        }

        #endregion

        #region NewHandler()

        /// <summary>
        /// A new HTTP message handler asking so of every server it connects to.
        /// </summary>
        public static SocketsHttpHandler NewHandler()

            => new () {
                   SslOptions = new SslClientAuthenticationOptions {
                                    RemoteCertificateValidationCallback = Validate
                                }
               };

        #endregion


        #region (private static) RevokedIn(Chain)

        /// <summary>
        /// The first certificate of a chain built online that is revoked, as a sentence names it, or null for none.
        /// </summary>
        private static String? RevokedIn(X509Chain Chain)
        {

            var elements = Chain.ChainElements;

            for (var i = 0; i < elements.Count; i++)
                if (elements[i].ChainElementStatus.Any(status => status.Status.HasFlag(X509ChainStatusFlags.Revoked)))
                    return i == 0
                               ? "its certificate"
                               : $"the certificate of '{elements[i].Certificate.GetNameInfo(X509NameType.SimpleName, false)}' in its chain";

            return null;

        }

        #endregion

    }

}

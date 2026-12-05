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

using System.Collections.Concurrent;
using System.Threading.Channels;

using Newtonsoft.Json.Linq;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Bidirectional root-attestation exchange of a peer (SPECIFICATION.md, sections 8.4 and 8.5): attestations of the
    /// other server are verified with trusted keys (<see cref="RoamingNetworkPeerOptions.VerifyAttestation"/>), and
    /// attestations made or taken here are pushed via <c>addAttestations</c> without echoing received ones back, so every
    /// mirror URL listed in a trust anchor serves quorum-attested station and offer proofs.
    /// </summary>
    public sealed partial class RoamingNetworkPeer
    {

        #region Data

        private readonly ConcurrentDictionary<(RoamingNetworkCommit_Id CommitId, ETag ETag, String Role, String KeyId, Int64 SignedAtMs), Byte>  receivedAttestations  = [];

        #endregion


        #region (private static) AttestationIdentity(Attestation)

        private static (RoamingNetworkCommit_Id CommitId, ETag ETag, String Role, String KeyId, Int64 SignedAtMs) AttestationIdentity(RoamingNetworkAttestation Attestation)

            => (Attestation.CommitId,
                Attestation.ETag,
                Attestation.Role,
                Attestation.KeyId,
                Attestation.SignedAt.ToUnixTimeMilliseconds());

        #endregion

        #region (private) SynchronizeAttestationsAsync(Connection, CancellationToken)

        /// <summary>
        /// Take the attestations of the head of the other server after its commits; even when not verifying incoming
        /// attestations here, asking records what the other server already holds so we push only what it misses.
        /// </summary>
        private async Task SynchronizeAttestationsAsync(Connection         Connection,
                                                        CancellationToken  CancellationToken)
        {

            receivedAttestations.Clear();

            var answer = await Connection.RequestAsync("attestations", [], CancellationToken);

            if (answer.IsError)
            {
                RaiseError($"The other server tells no attestations: {answer.ErrorDescription}", null);
                return;
            }

            foreach (var attestationJSON in answer.GetPayloadJSON()?[POI_API.PropertyKeys.Attestations]?.OfType<JObject>() ?? [])
            {

                if (options.VerifyAttestation is not null)
                    TakeAttestation(attestationJSON);

                else if (RoamingNetworkAttestation.TryParse(attestationJSON, out var parsed, out _))
                    receivedAttestations.TryAdd(AttestationIdentity(parsed), 0);

            }

        }

        #endregion

        #region (private) TakeAttestation(AttestationJSON)

        /// <summary>
        /// Take an attestation of the other server; one this history refuses is told by an error.
        /// </summary>
        private void TakeAttestation(JObject AttestationJSON)
        {

            if (options.VerifyAttestation is not VerifyAttestationDelegate verifyAttestation)
                return;

            if (!RoamingNetworkAttestation.TryParse(AttestationJSON, out var attestation, out var errorResponse))
            {
                RaiseError("Invalid attestation: " + errorResponse, null);
                return;
            }

            // Remember first so History.OnAttestation does not echo it back to the server it came from.
            receivedAttestations.TryAdd(AttestationIdentity(attestation), 0);

            if (!History!.TryAddAttestation(attestation, verifyAttestation, out errorResponse))
                RaiseError("The attestation of the other server can not be taken: " + errorResponse, null);

        }

        #endregion

        #region (private) PushMissingAttestations / AttestationTaken / TryPushAttestationsAsync

        private void PushMissingAttestations(ChannelWriter<Object> Pushes)
        {

            foreach (var attestation in History!.CurrentAttestations())
                if (!receivedAttestations.ContainsKey(AttestationIdentity(attestation)))
                    Pushes.TryWrite(attestation);

        }

        private void AttestationTaken(RoamingNetworkAttestation Attestation)
        {

            if (Attestation.Subject is not null)
                return;

            if (!receivedAttestations.ContainsKey(AttestationIdentity(Attestation)))
                Volatile.Read(ref outgoing)?.Writer.TryWrite(Attestation);

        }

        private async Task<Boolean> TryPushAttestationsAsync(Connection                                Connection,
                                                             IReadOnlyList<RoamingNetworkAttestation>  Attestations,
                                                             CancellationToken                         CancellationToken)
        {

            var toSend = Attestations.Where(att => receivedAttestations.TryAdd(AttestationIdentity(att), 0)).ToArray();

            if (toSend.Length == 0)
                return true;

            var answer = await Connection.RequestAsync("addAttestations",
                                                       new JObject(new JProperty(POI_API.PropertyKeys.Attestations,
                                                                                 new JArray(toSend.Select(att => att.ToJSON(Embedded: true))))),
                                                       CancellationToken);

            if (answer.IsError)
            {
                // A read-only server with VerifyAttestation == null answers SecurityError; stop pushing attestations on
                // this connection without raising an unexpected error when VerifyAttestation is simply disabled there.
                if (answer.ErrorCode == POIWebSocketErrorCodes.SecurityError &&
                    answer.ErrorDescription?.Contains("not enabled", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return false;
                }

                RaiseError($"The other server takes no attestations: {answer.ErrorDescription}", null);
                return false;
            }

            return true;

        }

        #endregion

    }

}

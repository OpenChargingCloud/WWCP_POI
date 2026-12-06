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

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The witnesses a history waits for before it drops commits by compacting: a checkpoint it compacts to carries valid
    /// signatures of at least Required trusted witness organizations, besides the quorum of the roaming network operator,
    /// as compaction drops commits for good (SPECIFICATION.md, section 10.6).
    /// </summary>
    /// <param name="Required">How many trusted witness organizations must have signed a checkpoint; none when 0.</param>
    /// <param name="Witnesses">The witnesses trusted, each with the key trusted for it: a witness signature counts only where
    /// its signer is one of them and it verifies under that key, valid at its signedAt and for signing as a party.</param>
    /// <param name="Organizations">The organization of each witness, by its name: the witnesses of one organization count
    /// once. A witness not named here counts as an organization of its own.</param>
    public sealed record CompactionWitnesses(Int32                                 Required,
                                             IReadOnlyList<TrustedWitness>         Witnesses,
                                             IReadOnlyDictionary<String, String>?  Organizations   = null)
    {

        #region Suffice(Checkpoint)

        /// <summary>
        /// Whether the given checkpoint carries the signatures of the trusted witness organizations required.
        /// </summary>
        /// <param name="Checkpoint">A checkpoint.</param>
        public Boolean Suffice(RoamingNetworkCheckpoint Checkpoint)

            => Required <= 0 || OrganizationsOn(Checkpoint) >= Required;

        #endregion

        #region OrganizationsOn(Checkpoint)

        /// <summary>
        /// The number of trusted witness organizations whose valid signatures the given checkpoint carries: a signature of
        /// a witness not trusted here, by another key than the one trusted for it, by a key not valid at its signedAt or
        /// not for signing as a party, or that does not verify, is passed over, and so is a second one of the same key.
        /// </summary>
        /// <param name="Checkpoint">A checkpoint.</param>
        public Int32 OrganizationsOn(RoamingNetworkCheckpoint Checkpoint)
        {

            var organizations  = new HashSet<String>(StringComparer.Ordinal);
            var keys           = new HashSet<String>(StringComparer.Ordinal);

            foreach (var signature in Checkpoint.Signatures)
            {

                if (signature.Role != RoamingNetworkCommitSignatureRoles.Witness)
                    continue;

                if (Witnesses.FirstOrDefault(witness => witness.Witness == signature.Signer && witness.Key.Id == signature.KeyId) is TrustedWitness witness &&
                    witness.Key.IsValidAt(signature.SignedAt)  &&
                    witness.Key.MaySign(POIKeyUsages.Party)    &&
                    !keys.Contains(witness.Key.Id)             &&
                    Checkpoint.VerifySignature(signature, witness.Key.Key, witness.Key.Id, out _))
                {

                    keys.Add(witness.Key.Id);

                    organizations.Add(Organizations is not null &&
                                      Organizations.TryGetValue(witness.Witness, out var organization)
                                          ? organization
                                          : $"id:{witness.Witness}");

                }

            }

            return organizations.Count;

        }

        #endregion

    }

}

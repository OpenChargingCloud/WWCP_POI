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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The latest versions a client saw of roaming networks and of the price statements of their charging pools, charging
    /// stations and EVSEs: with them, a server giving an older one is found out, although all it gives is validly signed -
    /// a price statement without validUntil is valid until the next one (SPECIFICATION.md, section 12.1), so nothing it
    /// gives tells that there is a next one. Kept by the caller of ChargingStationProofClient.GetEVSE and given with every
    /// call: one for all EVSEs and roaming networks, also of calls at the same time. ToJSON() and TryParse(…) keep it across
    /// a restart. It is local state of the client (section 13.5) and proves nothing: what no server ever gave here is not
    /// missed.
    /// </summary>
    public sealed class LastSeenVersions
    {

        #region (class) PropertyKeys

        /// <summary>
        /// The property keys of the JSON representation.
        /// </summary>
        public static class PropertyKeys
        {

            /// <summary>
            /// The roaming networks seen.
            /// </summary>
            public const String  RoamingNetworks   = "roamingNetworks";

            /// <summary>
            /// The identification of a roaming network.
            /// </summary>
            public const String  RoamingNetworkId  = "roamingNetworkId";

            /// <summary>
            /// The commit of its version seen last.
            /// </summary>
            public const String  CommitId          = "commitId";

            /// <summary>
            /// The revision of the commit.
            /// </summary>
            public const String  Revision          = "revision";

            /// <summary>
            /// When that version was attested.
            /// </summary>
            public const String  AttestedAt        = "attestedAt";

            /// <summary>
            /// The price statement seen last of each entity.
            /// </summary>
            public const String  PriceStatements   = "priceStatements";

        }

        #endregion

        #region (record) SeenVersion(CommitId, Revision, AttestedAt)

        /// <summary>
        /// The version of a roaming network seen last.
        /// </summary>
        /// <param name="CommitId">Its commit.</param>
        /// <param name="Revision">The revision of the commit.</param>
        /// <param name="AttestedAt">When the last of the keys that attested it did so again: the earliest of their latest
        /// attestations, so that one key alone does not renew an old version of a quorum.</param>
        internal sealed record SeenVersion(RoamingNetworkCommit_Id  CommitId,
                                           UInt64                   Revision,
                                           DateTimeOffset           AttestedAt)
        {

            /// <summary>
            /// Whether it is an older version than the given one: another one, attested no later and of no higher revision.
            /// One attested later is none, also with a lower revision: it is what the operator says to be its version now,
            /// and the revisions of the next epoch begin at 0 again.
            /// </summary>
            public Boolean IsOlderThan(SeenVersion Other)

                => CommitId   != Other.CommitId   &&
                   AttestedAt <= Other.AttestedAt &&
                   Revision   <= Other.Revision;

        }

        #endregion

        #region (record) SeenNetwork(Version, PriceStatements)

        /// <summary>
        /// What was seen last of a roaming network: its version, and the price statement of each entity by its chain.
        /// </summary>
        internal sealed record SeenNetwork(SeenVersion                                                 Version,
                                           ImmutableDictionary<String, RoamingNetworkPriceStatement>  PriceStatements);

        #endregion

        #region Data

        private readonly Lock                                                 seenLock   = new ();
        private          ImmutableDictionary<RoamingNetwork_Id, SeenNetwork>  networks   = ImmutableDictionary<RoamingNetwork_Id, SeenNetwork>.Empty;

        #endregion

        #region Properties

        /// <summary>
        /// What is seen last by now, as it stays when more is seen: what an answer is compared with that was asked for now.
        /// </summary>
        internal ImmutableDictionary<RoamingNetwork_Id, SeenNetwork> Seen
        {
            get
            {
                lock (seenLock)
                {
                    return networks;
                }
            }
        }

        #endregion


        #region (internal) Take(EVSE, Before)

        /// <summary>
        /// Take the versions of the given EVSE as the latest ones seen; or tell why not, and take nothing of it, where it
        /// gives something older than what had been seen when it was asked for, or something else in the place of anything
        /// seen. Refused is:
        /// - an older version of the roaming network than the one seen last (SeenVersion.IsOlderThan);
        /// - an earlier price statement than the one seen last of the same entity, once that one is in force;
        /// - another price statement of the sequence of the one seen last, or a next one not naming its digest;
        /// - no price statement of the EVSE, its station or its pool, where the one seen last is still valid: the prices of
        ///   the charging tariff itself, or of the station or the pool, would be taken for the current ones.
        /// </summary>
        /// <param name="EVSE">An EVSE, as a server proved it, the signatures of its price statements verified: a server could
        /// else have every later statement refused with a high sequence.</param>
        /// <param name="Before">What had been seen when it was asked for (Seen): a server is not behind that answered while
        /// another one gave something new.</param>
        internal String? Take(ProvenEVSE                                           EVSE,
                              ImmutableDictionary<RoamingNetwork_Id, SeenNetwork>  Before)
        {

            var station       = EVSE.Station;
            var networkId     = station.RoamingNetworkId;
            var attestations  = station.Verification.Attestations;
            var attestation   = attestations.MaxBy(attestation => attestation.Revision)!;
            var version       = new SeenVersion(attestation.CommitId,
                                                attestation.Revision,
                                                attestations.
                                                    GroupBy(attestation  => attestation.KeyId).
                                                    Min    (attestations => attestations.Max(attestation => attestation.SignedAt)));

            var given         = EVSE.PriceStatements.
                                     GroupBy     (ChainOf, StringComparer.OrdinalIgnoreCase).
                                     ToDictionary(statements => statements.Key,
                                                  statements => statements.OrderBy(statement => statement.Sequence).ToArray(),
                                                  StringComparer.OrdinalIgnoreCase);

            lock (seenLock)
            {

                var before  = Before.  GetValueOrDefault(networkId);
                var now     = networks.GetValueOrDefault(networkId);

                #region Whether it is older than what had been seen, or contradicts what is seen

                if (before is not null && version.IsOlderThan(before.Version))
                    return $"The version of the roaming network '{networkId}' is an older one: revision {version.Revision}, attested at {version.AttestedAt.ToISO8601()}, after revision {before.Version.Revision}, attested at {before.Version.AttestedAt.ToISO8601()}, was seen!";

                foreach (var (chain, statements) in given)
                {

                    if (before?.PriceStatements.GetValueOrDefault(chain) is RoamingNetworkPriceStatement seenBefore)
                    {

                        if (Contradiction(seenBefore, statements) is String contradiction)
                            return contradiction;

                        // One seen that is not in force yet replaces nothing yet.
                        if (statements[^1].Sequence < seenBefore.Sequence && seenBefore.ValidFrom <= EVSE.At)
                            return $"The price statement {statements[^1].Sequence} of the {seenBefore.EntityType} '{seenBefore.EntityId}' is an older one: its price statement {seenBefore.Sequence} was seen!";

                    }

                    if (now?.PriceStatements.GetValueOrDefault(chain) is RoamingNetworkPriceStatement seenNow &&
                        Contradiction(seenNow, statements) is String contradictionNow)
                    {
                        return contradictionNow;
                    }

                }

                if (before is not null)
                {
                    foreach (var chain in new[] {
                                              VerifiedChargingStation.ChainOf(nameof(ChargingPool),     VerifiedChargingStation.IdOf(station.ChargingPool)),
                                              VerifiedChargingStation.ChainOf(nameof(ChargingStation),  VerifiedChargingStation.IdOf(station.ChargingStation)),
                                              VerifiedChargingStation.ChainOf(nameof(POI.EVSE),         EVSE.EVSEId.ToString())
                                          })
                    {
                        if (!given.ContainsKey(chain) &&
                            before.PriceStatements.TryGetValue(chain, out var missing) &&
                            missing.IsValidAt(EVSE.At) &&
                            station.OperatorSigningKeys.Any(key => key.Id == missing.KeyId && key.IsValidAt(EVSE.At)))
                        {
                            return $"The price statement of the {missing.EntityType} '{missing.EntityId}' is missing, although its price statement {missing.Sequence} was seen and is still valid!";
                        }
                    }
                }

                #endregion

                #region The latest of both

                var latest = now?.PriceStatements ?? ImmutableDictionary.Create<String, RoamingNetworkPriceStatement>(StringComparer.OrdinalIgnoreCase);

                foreach (var (chain, statements) in given)
                {
                    if (!latest.TryGetValue(chain, out var seen) || statements[^1].Sequence > seen.Sequence)
                        latest = latest.SetItem(chain, statements[^1]);
                }

                // Never back in time: a version of a higher revision may have been attested earlier, by another server.
                networks = networks.SetItem(networkId,
                                            new SeenNetwork(now is null
                                                                ? version
                                                                : version.IsOlderThan(now.Version)
                                                                      ? now.Version
                                                                      : version with { AttestedAt = version.AttestedAt > now.Version.AttestedAt
                                                                                                        ? version.AttestedAt
                                                                                                        : now.Version.AttestedAt },
                                                            latest));

                #endregion

            }

            return null;

        }

        #endregion

        #region (private static) Contradiction(Seen, Statements)

        /// <summary>
        /// Why the given price statements of an entity, in the order of their sequences, are not of one chain with the one
        /// seen of it, if they are not.
        /// </summary>
        private static String? Contradiction(RoamingNetworkPriceStatement    Seen,
                                             RoamingNetworkPriceStatement[]  Statements)
        {

            var entity = $"the {Seen.EntityType} '{Seen.EntityId}'";

            if (Statements.Any(statement => statement.Sequence == Seen.Sequence && statement.Digest != Seen.Digest))
                return $"The price statement {Seen.Sequence} of {entity} is another one than the one seen: a split view!";

            if (Statements.FirstOrDefault(statement => statement.Sequence > Seen.Sequence) is RoamingNetworkPriceStatement next)
            {

                if (next.Sequence == Seen.Sequence + 1 && next.Previous != Seen.Digest)
                    return $"The price statement {next.Sequence} of {entity} does not follow the one seen before!";

                if (next.Sequence - Seen.Sequence > RoamingNetworkHistory.MaxPriceStatementSequenceGap)
                    return $"The price statement {next.Sequence} of {entity} lies more than {RoamingNetworkHistory.MaxPriceStatementSequenceGap} beyond the one seen before, {Seen.Sequence}!";

            }

            return null;

        }

        #endregion

        #region (private static) ChainOf(PriceStatement)

        private static String ChainOf(RoamingNetworkPriceStatement PriceStatement)

            => VerifiedChargingStation.ChainOf(PriceStatement.EntityType, PriceStatement.EntityId);

        #endregion


        #region Forget(RoamingNetworkId)

        /// <summary>
        /// Forget what was seen of the given roaming network, e.g. when its operator says that what its servers give now is
        /// right although it contradicts what was seen: the next answer is taken as the first one.
        /// </summary>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <returns>Whether anything was seen of it.</returns>
        public Boolean Forget(RoamingNetwork_Id RoamingNetworkId)
        {
            lock (seenLock)
            {

                var seen  = networks.ContainsKey(RoamingNetworkId);
                networks  = networks.Remove(RoamingNetworkId);

                return seen;

            }
        }

        #endregion


        #region (static) TryParse(Text, out LastSeenVersions, out ErrorResponse)

        /// <summary>
        /// Try to parse the given text of the JSON representation, what ToJSON() gave. It is read as it was seen, its
        /// signatures not verified again: keep it where only the client writes.
        /// </summary>
        /// <param name="Text">The text.</param>
        /// <param name="LastSeenVersions">The latest versions seen.</param>
        /// <param name="ErrorResponse">Why it is none.</param>
        public static Boolean TryParse(String                                      Text,
                                       [NotNullWhen(true)]  out LastSeenVersions?  LastSeenVersions,
                                       [NotNullWhen(false)] out String?            ErrorResponse)
        {

            LastSeenVersions = null;

            JToken json;

            try
            {
                json = POIJSON.Read(Text);
            }
            catch (Exception e)
            {
                ErrorResponse = $"The latest versions seen are no JSON: {e.Message}";
                return false;
            }

            if (json is not JObject jsonObject || jsonObject[PropertyKeys.RoamingNetworks] is not JArray networksJSON)
            {
                ErrorResponse = $"The latest versions seen are a JSON object with an array '{PropertyKeys.RoamingNetworks}'!";
                return false;
            }

            var networks = ImmutableDictionary.CreateBuilder<RoamingNetwork_Id, SeenNetwork>();

            foreach (var networkJSON in networksJSON)
            {

                if (networkJSON is not JObject network ||
                    !RoamingNetwork_Id.      TryParse(network[PropertyKeys.RoamingNetworkId]?.ToString() ?? "", out var networkId) ||
                    !RoamingNetworkCommit_Id.TryParse(network[PropertyKeys.CommitId]?.        ToString(),       out var commitId)  ||
                    !UInt64.TryParse(network[PropertyKeys.Revision]?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) ||
                    network[PropertyKeys.AttestedAt]?.ToString() is not String attestedAtText ||
                    !DateTimeOffset.TryParse(attestedAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var attestedAt) ||
                    network[PropertyKeys.PriceStatements] is not JArray statementsJSON)
                {
                    ErrorResponse = "The latest versions seen name an invalid roaming network!";
                    return false;
                }

                var statements = ImmutableDictionary.CreateBuilder<String, RoamingNetworkPriceStatement>(StringComparer.OrdinalIgnoreCase);

                foreach (var statementJSON in statementsJSON)
                {

                    String? statementError = null;

                    if (statementJSON is not JObject statementObject ||
                        !RoamingNetworkPriceStatement.TryParse(statementObject, out var statement, out statementError))
                    {
                        ErrorResponse = $"The latest versions seen of the roaming network '{networkId}' have an invalid price statement: {statementError ?? "no JSON object"}";
                        return false;
                    }

                    if (statement.RoamingNetworkId != networkId || !statements.TryAdd(ChainOf(statement), statement))
                    {
                        ErrorResponse = $"The price statement {statement.Sequence} of the {statement.EntityType} '{statement.EntityId}' is of another roaming network than '{networkId}', or a second one of its entity!";
                        return false;
                    }

                }

                if (!networks.TryAdd(networkId, new SeenNetwork(new SeenVersion(commitId, revision, attestedAt), statements.ToImmutable())))
                {
                    ErrorResponse = $"The latest versions seen name the roaming network '{networkId}' twice!";
                    return false;
                }

            }

            LastSeenVersions  = new LastSeenVersions() { networks = networks.ToImmutable() };
            ErrorResponse     = null;
            return true;

        }

        #endregion

        #region ToJSON()

        /// <summary>
        /// The JSON representation of what is seen last by now, to be kept across a restart.
        /// </summary>
        public JObject ToJSON()

            => new (
                   new JProperty(PropertyKeys.RoamingNetworks,
                                 new JArray(Seen.OrderBy(network => network.Key.ToString(), StringComparer.Ordinal).
                                                 Select (network => new JObject(
                                                                        new JProperty(PropertyKeys.RoamingNetworkId,  network.Key.ToString()),
                                                                        new JProperty(PropertyKeys.CommitId,          network.Value.Version.CommitId.ToString()),
                                                                        new JProperty(PropertyKeys.Revision,          network.Value.Version.Revision),
                                                                        new JProperty(PropertyKeys.AttestedAt,        network.Value.Version.AttestedAt.ToISO8601()),
                                                                        new JProperty(PropertyKeys.PriceStatements,   new JArray(network.Value.PriceStatements.
                                                                                                                                     OrderBy(statement => statement.Key, StringComparer.Ordinal).
                                                                                                                                     Select (statement => statement.Value.ToJSON())))
                                                                    ))))
               );

        #endregion

    }

}

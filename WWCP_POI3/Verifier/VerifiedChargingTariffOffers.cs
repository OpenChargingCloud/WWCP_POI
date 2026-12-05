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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The charging tariff offers of a charging station operator and of an optional e-mobility provider at an EVSE, as a
    /// verified offer proof gives them (SPECIFICATION.md, sections 8.4 and 14.7), as WWCP_POI.TS verifyChargingTariffOffers
    /// gives them: proves both which offers cover and apply by their times at the EVSE and that no higher-precedence or
    /// additional offer of the queried party was withheld.
    /// </summary>
    public sealed class VerifiedChargingTariffOffers
    {

        #region Properties

        /// <summary>
        /// The roaming network of the proof.
        /// </summary>
        public RoamingNetwork_Id                     RoamingNetworkId            { get; }

        /// <summary>
        /// The proven EVSE identification, as the roaming network writes it.
        /// </summary>
        public String                                EVSEId                      { get; }

        /// <summary>
        /// The proven charging station identification, as the roaming network writes it.
        /// </summary>
        public String                                ChargingStationId           { get; }

        /// <summary>
        /// The proven charging pool identification, as the roaming network writes it.
        /// </summary>
        public String                                ChargingPoolId              { get; }

        /// <summary>
        /// The IANA time zone of the charging pool as it is at runtime, or null when UTC applies.
        /// </summary>
        public String?                               TimeZone                    { get; }

        /// <summary>
        /// The charging station operator, as the proof gives it.
        /// </summary>
        public JObject                               Operator                    { get; }

        /// <summary>
        /// The effective charging pool of the EVSE, as its skeleton.
        /// </summary>
        public JObject                               ChargingPool                { get; }

        /// <summary>
        /// The effective charging station of the EVSE, with its effective EVSEs.
        /// </summary>
        public JObject                               ChargingStation             { get; }

        /// <summary>
        /// The effective EVSE.
        /// </summary>
        public JObject                               EVSE                        { get; }

        /// <summary>
        /// The effective regular charging tariffs the EVSE takes, in the order it names them.
        /// </summary>
        public ImmutableArray<JObject>               RegularTariffs              { get; }

        /// <summary>
        /// The requested e-mobility provider identification, if any.
        /// </summary>
        public EMobilityProvider_Id?                 ProviderRequested           { get; }

        /// <summary>
        /// The requested e-mobility provider as the proof gives it, or null when none was requested or it is proven absent.
        /// </summary>
        public JObject?                              Provider                    { get; }

        /// <summary>
        /// All charging tariff offers of the operator covering the EVSE, in the ordinal order of their identifications.
        /// </summary>
        public ImmutableArray<JObject>               OperatorCoveringOffers      { get; }

        /// <summary>
        /// All charging tariff offers of the operator covering the EVSE that apply by their times at the verification time, in
        /// the ordinal order of their identifications.
        /// </summary>
        public ImmutableArray<JObject>               OperatorApplicableOffers    { get; }

        /// <summary>
        /// All charging tariff offers of the requested provider covering the EVSE, in the ordinal order of their identifications.
        /// </summary>
        public ImmutableArray<JObject>               ProviderCoveringOffers      { get; }

        /// <summary>
        /// The single charging tariff offer of the requested provider covering the EVSE that applies at the verification time
        /// (by ChargingTariffOffer.Precedes), or null when none applies.
        /// </summary>
        public JObject?                              ProviderApplicableOffer     { get; }

        /// <summary>
        /// All applicable offers at the EVSE at the verification time: OperatorApplicableOffers followed by
        /// ProviderApplicableOffer when present (as RoamingNetwork.ApplicableOffers gives them for the operator and provider).
        /// </summary>
        public ImmutableArray<JObject>               ApplicableOffers            { get; }

        /// <summary>
        /// Runtime exhaustion (Status == exhausted) is outside the version Merkle tree (SPECIFICATION.md, section 9.5 point 2).
        /// </summary>
        public String                                ExhaustionStatus            { get; } = "not-proven";

        /// <summary>
        /// Session-level eligibility such as maxSessionsPerContract is outside the version Merkle tree (section 9.4).
        /// </summary>
        public String                                SessionEligibility          { get; } = "not-proven";

        /// <summary>
        /// The commit of the version of the proof.
        /// </summary>
        public RoamingNetworkCommit_Id?              CommitId                    { get; }

        /// <summary>
        /// The revision of the version of the proof.
        /// </summary>
        public UInt64?                               Revision                    { get; }

        /// <summary>
        /// What the proof attests, and by whom.
        /// </summary>
        public RoamingNetworkProofVerification       Verification                { get; }

        /// <summary>
        /// Warnings such as trust-anchor display text mismatches.
        /// </summary>
        public ImmutableArray<String>                Warnings                    { get; }

        #endregion

        #region (private) Constructor(s)

        private VerifiedChargingTariffOffers(RoamingNetwork_Id                RoamingNetworkId,
                                             String                           EVSEId,
                                             String                           ChargingStationId,
                                             String                           ChargingPoolId,
                                             String?                          TimeZone,
                                             JObject                          Operator,
                                             JObject                          ChargingPool,
                                             JObject                          ChargingStation,
                                             JObject                          EVSE,
                                             IEnumerable<JObject>             RegularTariffs,
                                             EMobilityProvider_Id?            ProviderRequested,
                                             JObject?                         Provider,
                                             IEnumerable<JObject>             OperatorCoveringOffers,
                                             IEnumerable<JObject>             OperatorApplicableOffers,
                                             IEnumerable<JObject>             ProviderCoveringOffers,
                                             JObject?                         ProviderApplicableOffer,
                                             RoamingNetworkCommit_Id?         CommitId,
                                             UInt64?                          Revision,
                                             RoamingNetworkProofVerification  Verification,
                                             IEnumerable<String>              Warnings)
        {

            var operatorApplicable = OperatorApplicableOffers.ToImmutableArray();

            this.RoamingNetworkId          = RoamingNetworkId;
            this.EVSEId                    = EVSEId;
            this.ChargingStationId         = ChargingStationId;
            this.ChargingPoolId            = ChargingPoolId;
            this.TimeZone                  = TimeZone;
            this.Operator                  = Operator;
            this.ChargingPool              = ChargingPool;
            this.ChargingStation           = ChargingStation;
            this.EVSE                      = EVSE;
            this.RegularTariffs            = [ .. RegularTariffs ];
            this.ProviderRequested         = ProviderRequested;
            this.Provider                  = Provider;
            this.OperatorCoveringOffers    = [ .. OperatorCoveringOffers ];
            this.OperatorApplicableOffers  = operatorApplicable;
            this.ProviderCoveringOffers    = [ .. ProviderCoveringOffers ];
            this.ProviderApplicableOffer   = ProviderApplicableOffer;
            this.ApplicableOffers          = ProviderApplicableOffer is not null
                                                 ? [ .. operatorApplicable, ProviderApplicableOffer ]
                                                 : operatorApplicable;
            this.CommitId                  = CommitId;
            this.Revision                  = Revision;
            this.Verification              = Verification;
            this.Warnings                  = [ .. Warnings ];

        }

        #endregion


        #region (static) TryVerify(TrustContext, Proof, EVSEId, out Offers, out ErrorResponse, EMobilityProviderId = null)

        /// <summary>
        /// Verify the given offer proof against the given trust context (SPECIFICATION.md, sections 8.4, 8.6 and 14.7).
        /// </summary>
        public static Boolean TryVerify(RoamingNetworkTrustContext                              TrustContext,
                                        RoamingNetworkProof                                     Proof,
                                        String                                                  EVSEId,
                                        [NotNullWhen(true)]  out VerifiedChargingTariffOffers?  Offers,
                                        [NotNullWhen(false)] out String?                        ErrorResponse,
                                        String?                                                 EMobilityProviderId   = null)
        {

            Offers = null;

            if (!EVSE_Id.TryParse(EVSEId ?? "", out var parsedEVSEId))
            {
                ErrorResponse = $"Invalid EVSE identification '{EVSEId}'!";
                return false;
            }

            EMobilityProvider_Id? parsedProviderId = null;

            if (EMobilityProviderId is not null)
            {
                if (!EMobilityProvider_Id.TryParse(EMobilityProviderId, out var pid))
                {
                    ErrorResponse = $"Invalid e-mobility provider identification '{EMobilityProviderId}'!";
                    return false;
                }
                parsedProviderId = pid;
            }

            if (!Proof.TryVerify(TrustContext, out var verification, out ErrorResponse))
                return false;

            return TryGive(Proof,
                           verification,
                           Proof.TrustAnchorTextMismatch(TrustContext.TrustAnchor),
                           EVSEId!,
                           parsedEVSEId,
                           EMobilityProviderId,
                           parsedProviderId,
                           TrustContext.EvaluatedAt,
                           out Offers,
                           out ErrorResponse);

        }

        #endregion

        #region (static) TryVerify(TrustAnchor,  Proof, EVSEId, out Offers, out ErrorResponse, EMobilityProviderId = null, At = null)

        /// <summary>
        /// Verify the given offer proof against the given trust anchor at the given time, now by default (SPECIFICATION.md,
        /// sections 8.4, 8.6 and 14.7).
        /// </summary>
        public static Boolean TryVerify(RoamingNetworkTrustAnchor                               TrustAnchor,
                                        RoamingNetworkProof                                     Proof,
                                        String                                                  EVSEId,
                                        [NotNullWhen(true)]  out VerifiedChargingTariffOffers?  Offers,
                                        [NotNullWhen(false)] out String?                        ErrorResponse,
                                        String?                                                 EMobilityProviderId   = null,
                                        DateTimeOffset?                                         At                    = null)
        {

            Offers = null;

            if (!EVSE_Id.TryParse(EVSEId ?? "", out var parsedEVSEId))
            {
                ErrorResponse = $"Invalid EVSE identification '{EVSEId}'!";
                return false;
            }

            EMobilityProvider_Id? parsedProviderId = null;

            if (EMobilityProviderId is not null)
            {
                if (!EMobilityProvider_Id.TryParse(EMobilityProviderId, out var pid))
                {
                    ErrorResponse = $"Invalid e-mobility provider identification '{EMobilityProviderId}'!";
                    return false;
                }
                parsedProviderId = pid;
            }

            var at = At ?? Timestamp.Now;

            if (!Proof.TryVerify(TrustAnchor, out var verification, out ErrorResponse, at))
                return false;

            return TryGive(Proof,
                           verification,
                           Proof.TrustAnchorTextMismatch(TrustAnchor),
                           EVSEId!,
                           parsedEVSEId,
                           EMobilityProviderId,
                           parsedProviderId,
                           at,
                           out Offers,
                           out ErrorResponse);

        }

        #endregion


        #region (private static) TryGive(...)

        private static Boolean TryGive(RoamingNetworkProof                                     Proof,
                                       RoamingNetworkProofVerification                         Verification,
                                       String?                                                 TextMismatch,
                                       String                                                  RequestedEVSEText,
                                       EVSE_Id                                                 TargetEVSEId,
                                       String?                                                 RequestedProviderText,
                                       EMobilityProvider_Id?                                   TargetProviderId,
                                       DateTimeOffset                                          At,
                                       [NotNullWhen(true)]  out VerifiedChargingTariffOffers?  Offers,
                                       [NotNullWhen(false)] out String?                        ErrorResponse)
        {

            Offers = null;

            #region 1. Validate parties given in the proof (strictly ascending written @id order)

            if (!TryValidateOrderedParties(Proof,
                                           RoamingNetwork.PropertyKeys.ChargingStationOperators,
                                           "charging station operator",
                                           idText => ChargingStationOperator_Id.TryParse(idText, out var csoId) && csoId.ToString() == idText
                                                         ? csoId
                                                         : (ChargingStationOperator_Id?) null,
                                           out var givenOperatorsByPrefix,
                                           out ErrorResponse))
            {
                return false;
            }

            if (!TryValidateOrderedParties(Proof,
                                           RoamingNetwork.PropertyKeys.EMobilityProviders,
                                           "e-mobility provider",
                                           idText => EMobilityProvider_Id.TryParse(idText, out var empId) && empId.ToString() == idText
                                                         ? PrefixOf(empId)
                                                         : (ChargingStationOperator_Id?) null,
                                           out var givenProvidersByPrefix,
                                           out ErrorResponse))
            {
                return false;
            }

            #endregion

            #region 2. Locate the unique proven charging station, pool and EVSE under its operator

            var found = (from   @operator in Proof.Given(RoamingNetwork.PropertyKeys.ChargingStationOperators)
                         where  ChargingStationOperator_Id.TryParse(IdOf(@operator), out var csoId) && csoId == TargetEVSEId.OperatorId
                         from   pool      in Proof.GivenBelow(@operator, ChargingStationOperator.PropertyKeys.ChargingPools)
                         from   station   in Proof.GivenBelow(pool,      POI.ChargingPool.PropertyKeys.ChargingStations)
                         where  station[POI.ChargingStation.PropertyKeys.EVSEs] is JArray
                         from   evse      in (station[POI.ChargingStation.PropertyKeys.EVSEs] as JArray)!.OfType<JObject>()
                         where  EVSE_Id.TryParse(IdOf(evse), out var foundEVSEId) && foundEVSEId == TargetEVSEId
                         select (Operator: @operator, Pool: pool, Station: station, EVSE: evse)).ToArray();

            if (found.Length != 1)
            {
                ErrorResponse = found.Length == 0
                                    ? $"The proof gives no charging station of the EVSE '{RequestedEVSEText}' completely!"
                                    : $"The proof gives more than one charging station of the EVSE '{RequestedEVSEText}'!";
                return false;
            }

            var (rawOperatorJSON, poolJSON, stationJSON, evseJSON) = found[0];

            var actualOperatorId  = ChargingStationOperator_Id.Parse(IdOf(rawOperatorJSON));
            var actualPoolText    = IdOf(poolJSON);
            var actualStationText = IdOf(stationJSON);
            var actualEVSEText    = IdOf(evseJSON);

            if (!ChargingPool_Id.TryParse(actualPoolText, out var actualPoolId) || actualPoolId.OperatorId != actualOperatorId)
            {
                ErrorResponse = $"Invalid charging pool '{actualPoolText}' in the proof!";
                return false;
            }

            if (!ChargingStation_Id.TryParse(actualStationText, out var actualStationId) || actualStationId.OperatorId != actualOperatorId)
            {
                ErrorResponse = $"Invalid charging station '{actualStationText}' in the proof!";
                return false;
            }

            var actualEVSEId = EVSE_Id.Parse(actualEVSEText);

            #endregion

            #region 3. Validate pool runtime time zone and regular EVSE tariffs

            String?      timeZoneName  = null;
            TimeZoneInfo timeZoneInfo  = TimeZoneInfo.Utc;

            if (poolJSON[POI.ChargingPool.PropertyKeys.TimeZone] is JToken timeZoneToken)
            {

                var rawZone = timeZoneToken.Type == JTokenType.String ? timeZoneToken.Value<String>()?.Trim() : null;

                if (String.IsNullOrEmpty(rawZone) ||
                    !Time_Zone.TryParse(rawZone, out var parsedZone) ||
                    !POITimeZones.TryFind(parsedZone, out var resolvedZone))
                {
                    ErrorResponse = $"The time zone '{rawZone ?? timeZoneToken.ToString()}' of the charging pool '{actualPoolText}' is no time zone of a region of the IANA time zone database this reader knows!";
                    return false;
                }

                timeZoneName = parsedZone.ToString();
                timeZoneInfo = resolvedZone;

            }

            var givenTariffs    = Proof.GivenBelow(rawOperatorJSON, ChargingStationOperator.PropertyKeys.ChargingTariffs).ToArray();
            var regularTariffs  = new List<JObject>();

            if (evseJSON[POI.EVSE.PropertyKeys.ChargingTariffIds] is JToken tariffIdsToken)
            {

                if (tariffIdsToken is not JArray tariffIdsArray || tariffIdsArray.Any(item => item.Type != JTokenType.String))
                {
                    ErrorResponse = $"Invalid chargingTariffIds of the EVSE '{actualEVSEText}' in the proof!";
                    return false;
                }

                foreach (var idText in tariffIdsArray.Select(item => item.Value<String>()!))
                {

                    if (!ChargingTariff_Id.TryParse(idText, out var wantedTariffId))
                    {
                        ErrorResponse = $"Invalid charging tariff identification '{idText}' of the EVSE '{actualEVSEText}' in the proof!";
                        return false;
                    }

                    var tariffJSON = givenTariffs.FirstOrDefault(t => ChargingTariff_Id.TryParse(IdOf(t), out var tid) && tid == wantedTariffId);

                    if (tariffJSON is null)
                    {
                        ErrorResponse = $"The charging tariff '{idText}' of the EVSE '{actualEVSEText}' is not given by the proof!";
                        return false;
                    }

                    if (!ChargingTariff.TryParse(tariffJSON, out var parsedTariff, out var tariffError) ||
                        parsedTariff.Currency is null                                                    ||
                        parsedTariff.Elements.IsEmpty)
                    {
                        ErrorResponse = $"The charging tariff '{idText}' of the EVSE '{actualEVSEText}' in the proof is invalid: {tariffError ?? "an effective charging tariff must have a currency and elements!"}";
                        return false;
                    }

                    regularTariffs.Add(tariffJSON);

                }

            }

            #endregion

            #region 4. Parse and validate all groups given in the proof

            var evseGroups     = new Dictionary<EVSEGroup_Id,            EVSEGroup>();
            var stationGroups  = new Dictionary<ChargingStationGroup_Id, ChargingStationGroup>();
            var poolGroups     = new Dictionary<ChargingPoolGroup_Id,    ChargingPoolGroup>();

            foreach (var (prefix, csoJSON) in givenOperatorsByPrefix)
            {
                if (!TryReadGroups(Proof, csoJSON, ChargingStationOperator.PropertyKeys.EVSEGroups, "EVSE group",
                                   (JObject j, [NotNullWhen(true)] out EVSEGroup? g, [NotNullWhen(false)] out String? e) => EVSEGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix && g.EVSEIds.All(m => m.OperatorId == prefix),
                                   evseGroups, out ErrorResponse) ||
                    !TryReadGroups(Proof, csoJSON, ChargingStationOperator.PropertyKeys.ChargingStationGroups, "charging station group",
                                   (JObject j, [NotNullWhen(true)] out ChargingStationGroup? g, [NotNullWhen(false)] out String? e) => ChargingStationGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix && g.ChargingStationIds.All(m => m.OperatorId == prefix),
                                   stationGroups, out ErrorResponse) ||
                    !TryReadGroups(Proof, csoJSON, ChargingStationOperator.PropertyKeys.ChargingPoolGroups, "charging pool group",
                                   (JObject j, [NotNullWhen(true)] out ChargingPoolGroup? g, [NotNullWhen(false)] out String? e) => ChargingPoolGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix && g.ChargingPoolIds.All(m => m.OperatorId == prefix),
                                   poolGroups, out ErrorResponse))
                {
                    return false;
                }
            }

            foreach (var (prefix, empJSON) in givenProvidersByPrefix)
            {
                if (!TryReadGroups(Proof, empJSON, EMobilityProvider.PropertyKeys.EVSEGroups, "EVSE group",
                                   (JObject j, [NotNullWhen(true)] out EVSEGroup? g, [NotNullWhen(false)] out String? e) => EVSEGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix,
                                   evseGroups, out ErrorResponse) ||
                    !TryReadGroups(Proof, empJSON, EMobilityProvider.PropertyKeys.ChargingStationGroups, "charging station group",
                                   (JObject j, [NotNullWhen(true)] out ChargingStationGroup? g, [NotNullWhen(false)] out String? e) => ChargingStationGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix,
                                   stationGroups, out ErrorResponse) ||
                    !TryReadGroups(Proof, empJSON, EMobilityProvider.PropertyKeys.ChargingPoolGroups, "charging pool group",
                                   (JObject j, [NotNullWhen(true)] out ChargingPoolGroup? g, [NotNullWhen(false)] out String? e) => ChargingPoolGroup.TryParse(j, out g, out e),
                                   g => g.Id, g => g.Id.ToString(), g => g.Id.OperatorId == prefix,
                                   poolGroups, out ErrorResponse))
                {
                    return false;
                }
            }

            #endregion

            #region 5. Validate operator offers (complete, strong group references, non-overlapping at EVSE)

            var actualOperatorText = IdOf(rawOperatorJSON);

            if (!RoamingNetworkProof.GivesCompletely(rawOperatorJSON, ChargingStationOperator.PropertyKeys.ChargingTariffOffers))
            {
                ErrorResponse = $"The proof does not give the charging tariff offers of the operator '{actualOperatorText}' completely!";
                return false;
            }

            var seenOfferIds     = new HashSet<ChargingTariffOffer_Id>();
            var operatorOffers   = new List<(ChargingTariffOffer Offer, JObject JSON)>();

            if (!TryReadOffersArray(rawOperatorJSON,
                                    ChargingStationOperator.PropertyKeys.ChargingTariffOffers,
                                    $"the operator '{actualOperatorText}'",
                                    seenOfferIds,
                                    operatorOffers,
                                    out ErrorResponse))
            {
                return false;
            }

            var operatorEigenEVSEGroups     = Proof.GivenBelow(rawOperatorJSON, ChargingStationOperator.PropertyKeys.EVSEGroups).           Select(g => EVSEGroup_Id.           Parse(IdOf(g))).ToHashSet();
            var operatorEigenStationGroups  = Proof.GivenBelow(rawOperatorJSON, ChargingStationOperator.PropertyKeys.ChargingStationGroups).Select(g => ChargingStationGroup_Id.Parse(IdOf(g))).ToHashSet();
            var operatorEigenPoolGroups     = Proof.GivenBelow(rawOperatorJSON, ChargingStationOperator.PropertyKeys.ChargingPoolGroups).   Select(g => ChargingPoolGroup_Id.   Parse(IdOf(g))).ToHashSet();

            foreach (var (offer, _) in operatorOffers)
            {

                foreach (var namedOperator in offer.ChargingStationOperatorIds)
                    if (namedOperator != actualOperatorId)
                    {
                        ErrorResponse = $"The charging tariff offer '{offer.Id}' of the operator '{actualOperatorText}' must not name the operator '{namedOperator}'!";
                        return false;
                    }

                foreach (var groupId in offer.EVSEGroupIds)
                    if (groupId.OperatorId != actualOperatorId || !operatorEigenEVSEGroups.Contains(groupId))
                    {
                        ErrorResponse = $"The EVSE group '{groupId}' of the charging tariff offer '{offer.Id}' is not given by the proof!";
                        return false;
                    }

                foreach (var groupId in offer.ChargingStationGroupIds)
                    if (groupId.OperatorId != actualOperatorId || !operatorEigenStationGroups.Contains(groupId))
                    {
                        ErrorResponse = $"The charging station group '{groupId}' of the charging tariff offer '{offer.Id}' is not given by the proof!";
                        return false;
                    }

                foreach (var groupId in offer.ChargingPoolGroupIds)
                    if (groupId.OperatorId != actualOperatorId || !operatorEigenPoolGroups.Contains(groupId))
                    {
                        ErrorResponse = $"The charging pool group '{groupId}' of the charging tariff offer '{offer.Id}' is not given by the proof!";
                        return false;
                    }

            }

            Boolean CoversTarget(ChargingTariffOffer Offer)
                => Offer.Covers(actualEVSEId,
                                actualStationId,
                                actualPoolId,
                                id => evseGroups.   GetValueOrDefault(id),
                                id => stationGroups.GetValueOrDefault(id),
                                id => poolGroups.   GetValueOrDefault(id));

            var operatorCovering = operatorOffers.Where(item => CoversTarget(item.Offer)).ToArray();

            for (var i = 0; i < operatorCovering.Length; i++)
                for (var j = i + 1; j < operatorCovering.Length; j++)
                    if (ChargingTariffOffer.Overlap(operatorCovering[i].Offer, operatorCovering[j].Offer, timeZoneInfo))
                    {
                        ErrorResponse = $"The charging tariff offers '{operatorCovering[i].Offer.Id}' and '{operatorCovering[j].Offer.Id}' of the operator '{actualOperatorText}' overlap at the EVSE '{actualEVSEText}'!";
                        return false;
                    }

            var operatorApplicable = operatorCovering.Where(item => item.Offer.AppliesAt(At, timeZoneInfo)).Select(item => item.JSON).ToArray();

            #endregion

            #region 6. Validate optional requested provider offers, weak group references and absence bounds

            JObject?       rawProviderJSON          = null;
            var            providerCovering         = Array.Empty<(ChargingTariffOffer Offer, JObject JSON)>();
            JObject?       providerApplicableOffer  = null;

            if (TargetProviderId.HasValue)
            {

                var targetPrefix = PrefixOf(TargetProviderId.Value);

                if (!givenProvidersByPrefix.TryGetValue(targetPrefix, out rawProviderJSON))
                {
                    if (!ProvesProviderAbsent(Proof.RoamingNetwork, targetPrefix))
                    {
                        ErrorResponse = $"The proof neither gives the e-mobility provider '{RequestedProviderText}' nor proves its absence!";
                        return false;
                    }
                }
                else
                {

                    var actualProviderText = IdOf(rawProviderJSON);

                    if (!RoamingNetworkProof.GivesCompletely(rawProviderJSON, EMobilityProvider.PropertyKeys.ChargingTariffOffers))
                    {
                        ErrorResponse = $"The proof does not give the charging tariff offers of the e-mobility provider '{actualProviderText}' completely!";
                        return false;
                    }

                    var providerOffers = new List<(ChargingTariffOffer Offer, JObject JSON)>();

                    if (!TryReadOffersArray(rawProviderJSON,
                                            EMobilityProvider.PropertyKeys.ChargingTariffOffers,
                                            $"the e-mobility provider '{actualProviderText}'",
                                            seenOfferIds,
                                            providerOffers,
                                            out ErrorResponse))
                    {
                        return false;
                    }

                    Boolean ProvesGroupAbsent(ChargingStationOperator_Id Prefix, String ChildArray)
                        => (Prefix != actualOperatorId || RoamingNetworkProof.GivesCompletely(rawOperatorJSON, ChildArray)) &&
                           (givenProvidersByPrefix.TryGetValue(Prefix, out var empOfPrefix)
                                ? RoamingNetworkProof.GivesCompletely(empOfPrefix, ChildArray)
                                : ProvesProviderAbsent(Proof.RoamingNetwork, Prefix));

                    foreach (var (offer, _) in providerOffers)
                    {

                        if (offer.Sessions.HasValue || !offer.EMobilityProviderIds.IsEmpty)
                        {
                            ErrorResponse = $"The charging tariff offer '{offer.Id}' of the e-mobility provider '{actualProviderText}' must name neither sessions nor e-mobility providers!";
                            return false;
                        }

                        foreach (var groupId in offer.EVSEGroupIds)
                            if (!evseGroups.ContainsKey(groupId) && !ProvesGroupAbsent(groupId.OperatorId, EMobilityProvider.PropertyKeys.EVSEGroups))
                            {
                                ErrorResponse = $"The proof neither gives the EVSE group '{groupId}' of the charging tariff offer '{offer.Id}' nor proves its absence!";
                                return false;
                            }

                        foreach (var groupId in offer.ChargingStationGroupIds)
                            if (!stationGroups.ContainsKey(groupId) && !ProvesGroupAbsent(groupId.OperatorId, EMobilityProvider.PropertyKeys.ChargingStationGroups))
                            {
                                ErrorResponse = $"The proof neither gives the charging station group '{groupId}' of the charging tariff offer '{offer.Id}' nor proves its absence!";
                                return false;
                            }

                        foreach (var groupId in offer.ChargingPoolGroupIds)
                            if (!poolGroups.ContainsKey(groupId) && !ProvesGroupAbsent(groupId.OperatorId, EMobilityProvider.PropertyKeys.ChargingPoolGroups))
                            {
                                ErrorResponse = $"The proof neither gives the charging pool group '{groupId}' of the charging tariff offer '{offer.Id}' nor proves its absence!";
                                return false;
                            }

                    }

                    providerCovering = providerOffers.Where(item => CoversTarget(item.Offer)).ToArray();

                    (ChargingTariffOffer Offer, JObject JSON)? winning = null;

                    foreach (var candidate in providerCovering)
                        if (candidate.Offer.AppliesAt(At, timeZoneInfo) &&
                            (winning is null || ChargingTariffOffer.Precedes(candidate.Offer, winning.Value.Offer)))
                        {
                            winning = candidate;
                        }

                    providerApplicableOffer = winning?.JSON;

                }

            }

            #endregion

            var warnings = new List<String>();

            if (TextMismatch is not null)
                warnings.Add(TextMismatch);

            Offers         = new VerifiedChargingTariffOffers(RoamingNetwork_Id.Parse(IdOf(Proof.RoamingNetwork)),
                                                              actualEVSEText,
                                                              actualStationText,
                                                              actualPoolText,
                                                              timeZoneName,
                                                              rawOperatorJSON,
                                                              poolJSON,
                                                              stationJSON,
                                                              evseJSON,
                                                              regularTariffs,
                                                              TargetProviderId,
                                                              rawProviderJSON,
                                                              operatorCovering.Select(item => item.JSON),
                                                              operatorApplicable,
                                                              providerCovering.Select(item => item.JSON),
                                                              providerApplicableOffer,
                                                              Proof.CommitId,
                                                              Proof.Revision,
                                                              Verification,
                                                              warnings);
            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region (private static) Helpers

        private delegate Boolean TryGroupParser<TGroup>(JObject                              JSON,
                                                        [NotNullWhen(true)]  out TGroup?     Group,
                                                        [NotNullWhen(false)] out String?     ErrorResponse)
            where TGroup : class;

        private static ChargingStationOperator_Id PrefixOf(EMobilityProvider_Id ProviderId)

            => ChargingStationOperator_Id.Parse($"{ProviderId.CountryCode.Alpha2Code.ToUpperInvariant()}*{ProviderId.Suffix.ToUpperInvariant()}");

        private static String IdOf(JToken? JSON)

            => VerifiedChargingStation.IdOf(JSON);

        /// <summary>
        /// Validate that every entity given in a top-level party child array of the proof has a canonical written @id, is in
        /// strictly ascending ordinal @id order, and has a unique normalized prefix.
        /// </summary>
        private static Boolean TryValidateOrderedParties(RoamingNetworkProof                                               Proof,
                                                         String                                                            ChildArray,
                                                         String                                                            Description,
                                                         Func<String, ChargingStationOperator_Id?>                         ParseWrittenPrefix,
                                                         out Dictionary<ChargingStationOperator_Id, JObject>               ByPrefix,
                                                         [NotNullWhen(false)] out String?                                  ErrorResponse)
        {

            ByPrefix       = new Dictionary<ChargingStationOperator_Id, JObject>();
            ErrorResponse  = null;

            String? previousId = null;

            foreach (var party in Proof.Given(ChildArray))
            {

                var idText = IdOf(party);
                var prefix = ParseWrittenPrefix(idText);

                if (!prefix.HasValue)
                {
                    ErrorResponse = $"Invalid {Description} identification '{idText}' in the proof!";
                    return false;
                }

                if (previousId is not null && String.CompareOrdinal(previousId, idText) >= 0)
                {
                    ErrorResponse = $"The {Description}s in the proof must be in strictly ascending ordinal order of their identifications!";
                    return false;
                }

                if (!ByPrefix.TryAdd(prefix.Value, party))
                {
                    ErrorResponse = $"The {Description} '{idText}' must not be given twice in the proof!";
                    return false;
                }

                previousId = idText;

            }

            return true;

        }

        private static Boolean TryReadGroups<TGroupId, TGroup>(RoamingNetworkProof                 Proof,
                                                               JObject                             PartyJSON,
                                                               String                              ChildArray,
                                                               String                              What,
                                                               TryGroupParser<TGroup>              TryParse,
                                                               Func<TGroup, TGroupId>              IdSelector,
                                                               Func<TGroup, String>                TextSelector,
                                                               Func<TGroup, Boolean>               ValidForOwner,
                                                               Dictionary<TGroupId, TGroup>        Into,
                                                               [NotNullWhen(false)] out String?    ErrorResponse)
            where TGroupId : notnull
            where TGroup   : class
        {

            ErrorResponse = null;

            String? previousText = null;

            foreach (var groupJSON in Proof.GivenBelow(PartyJSON, ChildArray))
            {

                var rawId = IdOf(groupJSON);

                if (!TryParse(groupJSON, out var group, out var parseError) || TextSelector(group) != rawId)
                {
                    ErrorResponse = $"Invalid {What} '{rawId}' in the proof{(parseError is not null ? $": {parseError}" : "!")}";
                    return false;
                }

                if (previousText is not null && String.CompareOrdinal(previousText, rawId) >= 0)
                {
                    ErrorResponse = $"The {What}s in the proof must be in strictly ascending ordinal order of their identifications!";
                    return false;
                }

                if (!ValidForOwner(group))
                {
                    ErrorResponse = $"The {What} '{rawId}' in the proof is invalid for its owner '{IdOf(PartyJSON)}'!";
                    return false;
                }

                if (!Into.TryAdd(IdSelector(group), group))
                {
                    ErrorResponse = $"The {What} '{rawId}' must not be given twice in the proof!";
                    return false;
                }

                previousText = rawId;

            }

            return true;

        }

        private static Boolean TryReadOffersArray(JObject                                           PartyJSON,
                                                  String                                            ChildArray,
                                                  String                                            OwnerLabel,
                                                  HashSet<ChargingTariffOffer_Id>                   SeenOfferIds,
                                                  List<(ChargingTariffOffer Offer, JObject JSON)>   Into,
                                                  [NotNullWhen(false)] out String?                  ErrorResponse)
        {

            ErrorResponse = null;

            var token = PartyJSON[ChildArray];

            if (token is null)
                return true;

            if (token is not JArray array)
            {
                ErrorResponse = $"The charging tariff offers of {OwnerLabel} must be a JSON array!";
                return false;
            }

            if (array.Count == 0)
            {
                ErrorResponse = $"The empty chargingTariffOffers array of {OwnerLabel} must be omitted in written form!";
                return false;
            }

            String? previousText = null;

            foreach (var item in array)
            {

                if (item is not JObject offerJSON)
                {
                    ErrorResponse = $"Invalid charging tariff offer of {OwnerLabel} in the proof!";
                    return false;
                }

                var rawId = IdOf(offerJSON);

                if (!ChargingTariffOffer.TryParse(offerJSON, out var offer, out var parseError) || offer.Id.ToString() != rawId)
                {
                    ErrorResponse = $"Invalid charging tariff offer '{rawId}' of {OwnerLabel} in the proof{(parseError is not null ? $": {parseError}" : "!")}";
                    return false;
                }

                if (previousText is not null && String.CompareOrdinal(previousText, rawId) >= 0)
                {
                    ErrorResponse = $"The charging tariff offers of {OwnerLabel} must be in strictly ascending ordinal order of their identifications!";
                    return false;
                }

                if (!SeenOfferIds.Add(offer.Id))
                {
                    ErrorResponse = $"The charging tariff offer '{rawId}' must not be given twice in the proof!";
                    return false;
                }

                Into.Add((offer, offerJSON));
                previousText = rawId;

            }

            return true;

        }

        /// <summary>
        /// Whether the proof's eMobilityProviders child array proves that no provider with the given normalized prefix exists
        /// in the roaming network: either eMobilityProviders is complete (including absent when empty), or it is partial and
        /// bounds all three canonical spellings ("CC*PPP", "CC-PPP", "CCPPP") via @index 0, @size - 1, or adjacent @index i
        /// and i + 1.
        /// </summary>
        private static Boolean ProvesProviderAbsent(JObject                     RawRoamingNetwork,
                                                    ChargingStationOperator_Id  Prefix)
        {

            var rawProviders = RawRoamingNetwork[RoamingNetwork.PropertyKeys.EMobilityProviders];

            if (rawProviders is null)
                return true;

            if (rawProviders is JArray completeArray)
            {
                if (completeArray.Count == 0)
                    return false;

                return !completeArray.OfType<JObject>().
                                      Any(p => EMobilityProvider_Id.TryParse(IdOf(p), out var pid) && PrefixOf(pid) == Prefix);
            }

            if (rawProviders is not JObject partialObj                                                 ||
                RoamingNetworkProof.SizeOf(RawRoamingNetwork, RoamingNetwork.PropertyKeys.EMobilityProviders) is not UInt64 size ||
                size == 0                                                                              ||
                partialObj[POIEffectiveTree.LeavesProperty] is not JArray leavesArray)
            {
                return false;
            }

            var leaves = new List<(UInt64 Index, String Id)>();

            foreach (var leafToken in leavesArray)
            {
                if (leafToken is not JObject leafObj                                           ||
                    leafObj[POIEffectiveTree.IndexProperty]  is not JValue indexValue          ||
                    POIEffectiveTree.IntegerOf(indexValue)   is not Decimal indexDec           ||
                    indexDec < 0                                                               ||
                    leafObj[POIEffectiveTree.EntityProperty] is not JObject entityObj)
                {
                    return false;
                }

                var idText = IdOf(entityObj);

                if (!EMobilityProvider_Id.TryParse(idText, out var pid) || pid.ToString() != idText)
                    return false;

                if (PrefixOf(pid) == Prefix)
                    return false;

                leaves.Add(((UInt64) indexDec, idText));
            }

            var prefixText = Prefix.ToString();
            var cc         = prefixText[..2];
            var ppp        = prefixText[3..];

            foreach (var spelling in new[] { $"{cc}*{ppp}", $"{cc}-{ppp}", $"{cc}{ppp}" })
            {

                var boundedAtStart  = leaves.Any(leaf => leaf.Index == 0        && String.CompareOrdinal(spelling, leaf.Id) < 0);
                var boundedAtEnd    = leaves.Any(leaf => leaf.Index == size - 1 && String.CompareOrdinal(leaf.Id, spelling) < 0);
                var boundedBetween  = false;

                for (var i = 0; i < leaves.Count - 1; i++)
                    if (leaves[i].Index + 1 == leaves[i + 1].Index              &&
                        String.CompareOrdinal(leaves[i].Id, spelling)     < 0   &&
                        String.CompareOrdinal(spelling, leaves[i + 1].Id) < 0)
                    {
                        boundedBetween = true;
                        break;
                    }

                if (!boundedAtStart && !boundedAtEnd && !boundedBetween)
                    return false;

            }

            return true;

        }

        #endregion

    }

}

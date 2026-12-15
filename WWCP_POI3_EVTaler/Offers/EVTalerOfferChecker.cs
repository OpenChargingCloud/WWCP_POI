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
    /// The checks of every offer of an EV Taler session before it goes to the driver (concepts/EVTaler.md, section 6), as
    /// the offers server makes them, for whoever relays the offers of a backend: the offers server, or a web payment page
    /// of a charging station management system that calls its backend itself (decision D10). An offer is checked against
    /// the charging station as its proof gives it and the price statements held when the session was asked for, and against
    /// the offers accepted before it: the step after the last one, of this session and this EVSE, naming the exchange of
    /// the driver's coins, from step 2 on the signed meter value the station gave at the start, priced as the session is,
    /// and all offers together within the driver's cap. Once the session ended, no offer is accepted.
    /// </summary>
    public sealed class EVTalerOfferChecker
    {

        #region Data

        private readonly Lock                      checkerLock  = new ();

        private          EVTalerVerifiedStep?      lastStep;
        private          EVTalerSignedMeterValue?  startValue;
        private          Decimal                   offeredTotal;
        private          Boolean                   ended;

        #endregion

        #region Properties

        /// <summary>
        /// The session: the sessionId of every step.
        /// </summary>
        public String                                       SessionId             { get; }

        /// <summary>
        /// What the driver asked for: the EVSE, the step, the exchange of the coins and the cap.
        /// </summary>
        public EVTalerSessionRequest                        Request               { get; }

        /// <summary>
        /// The charging station of the EVSE, as its proof gives it, verified.
        /// </summary>
        public VerifiedChargingStation                      Station               { get; }

        /// <summary>
        /// The current price statements of the EVSE, its station and its pool, when the session was asked for.
        /// </summary>
        public IReadOnlyList<RoamingNetworkPriceStatement>  PriceStatements       { get; }

        /// <summary>
        /// A transparency software verifying signed meter values, for the offers from step 2 on.
        /// </summary>
        public EVTalerMeterValueVerifier?                   MeterValueVerifier    { get; }

        /// <summary>
        /// The last step accepted, verified; null before the first.
        /// </summary>
        public EVTalerVerifiedStep? LastStep
        {
            get
            {
                lock (checkerLock)
                {
                    return lastStep;
                }
            }
        }

        /// <summary>
        /// What all offers accepted cost together.
        /// </summary>
        public Decimal OfferedTotal
        {
            get
            {
                lock (checkerLock)
                {
                    return offeredTotal;
                }
            }
        }

        /// <summary>
        /// The signed meter value the station gave at the start, once it did.
        /// </summary>
        public EVTalerSignedMeterValue? StartValue
        {
            get
            {
                lock (checkerLock)
                {
                    return startValue;
                }
            }
        }

        /// <summary>
        /// Whether the session ended: no offer is accepted after it.
        /// </summary>
        public Boolean Ended
        {
            get
            {
                lock (checkerLock)
                {
                    return ended;
                }
            }
        }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Check the offers of the given session.
        /// </summary>
        /// <param name="SessionId">The session: the sessionId of every step.</param>
        /// <param name="Request">What the driver asked for.</param>
        /// <param name="Station">The charging station of the EVSE, as its proof gives it, verified.</param>
        /// <param name="PriceStatements">The current price statements of the EVSE, its station and its pool.</param>
        /// <param name="MeterValueVerifier">A transparency software verifying signed meter values, for the offers from step 2 on.</param>
        public EVTalerOfferChecker(String                                       SessionId,
                                   EVTalerSessionRequest                        Request,
                                   VerifiedChargingStation                      Station,
                                   IReadOnlyList<RoamingNetworkPriceStatement>  PriceStatements,
                                   EVTalerMeterValueVerifier?                   MeterValueVerifier   = null)
        {

            if (String.IsNullOrEmpty(SessionId))
                throw new ArgumentException("The offers of a session are checked with its sessionId!", nameof(SessionId));

            this.SessionId           = SessionId;
            this.Request             = Request;
            this.Station             = Station;
            this.PriceStatements     = PriceStatements;
            this.MeterValueVerifier  = MeterValueVerifier;

        }

        /// <summary>
        /// Check the offers of the session a backend is given to start.
        /// </summary>
        /// <param name="Session">The session, as the backend is given it.</param>
        /// <param name="MeterValueVerifier">A transparency software verifying signed meter values, for the offers from step 2 on.</param>
        public EVTalerOfferChecker(EVTalerSessionContext       Session,
                                   EVTalerMeterValueVerifier?  MeterValueVerifier   = null)

            : this(Session.SessionId,
                   Session.Request,
                   Session.Station,
                   Session.PriceStatements,
                   MeterValueVerifier)

        { }

        #endregion


        #region MeterValue(Value, At)

        /// <summary>
        /// A signed meter value the station gave, as the backend tells it (IEVTalerSessionEvents.MeterValue): the first one
        /// at the start is the one every offer from step 2 on must name.
        /// </summary>
        /// <param name="Value">The signed meter value.</param>
        /// <param name="At">When it was taken: EVTalerMeterValueAt.Start or EVTalerMeterValueAt.End.</param>
        public void MeterValue(EVTalerSignedMeterValue  Value,
                               String                   At)
        {
            if (At == EVTalerMeterValueAt.Start)
                lock (checkerLock)
                {
                    startValue ??= Value;
                }
        }

        #endregion

        #region End()

        /// <summary>
        /// The session ended, as charging stopped or it was settled: no offer is accepted after it.
        /// </summary>
        public void End()
        {
            lock (checkerLock)
            {
                ended = true;
            }
        }

        #endregion

        #region TryAccept(Offer, out Verified, out ErrorResponse)

        /// <summary>
        /// Check the given offer and, where it passes, take it as the last step: the next offer must follow it, and the cap
        /// counts it. An offer failing a check is not taken; whoever relays the offers does not relay it and ends the session
        /// (EVTalerStepBackend.StopSession), as the offers server does.
        /// </summary>
        /// <param name="Offer">The offer of the backend.</param>
        /// <param name="Verified">The step, verified.</param>
        /// <param name="ErrorResponse">Why it is refused.</param>
        public Boolean TryAccept(EVTalerOffer                                   Offer,
                                 [NotNullWhen(true)]  out EVTalerVerifiedStep?  Verified,
                                 [NotNullWhen(false)] out String?               ErrorResponse)
        {
            lock (checkerLock)
            {

                ErrorResponse = Check(Offer, out Verified);

                if (ErrorResponse is not null || Verified is null)
                {
                    Verified        = null;
                    ErrorResponse ??= "The offer is not verified!";
                    return false;
                }

                lastStep       = Verified;
                offeredTotal  += Verified.Terms.Amount;

                return true;

            }
        }

        #endregion


        #region (private) Check(Offer, out Verified)

        private String? Check(EVTalerOffer              Offer,
                              out EVTalerVerifiedStep?  Verified)
        {

            Verified = null;

            if (ended)
                return "The session has ended: no step is offered after it!";

            var expected = (lastStep?.Step.Step ?? 0) + 1;

            if (Offer.Step != expected)
                return $"Step {Offer.Step} is offered, not step {expected}, the one after the last!";

            if (!EVTalerContractTerms.TryParse(Offer.ContractTerms, out var terms, out var error))
                return $"The contract terms of the offer are invalid: {error}";

            if (terms.OrderId != Offer.OrderId)
                return $"The contract terms are of the order '{terms.OrderId}', not of '{Offer.OrderId}'!";

            if (!EVTalerPayURI.TryParse(Offer.TalerPayURI, out var payURI, out error))
                return $"The taler://pay URI of the offer is invalid: {error}";

            if (terms.Step.Step != Offer.Step)
                return $"The contract terms are of step {terms.Step.Step}, not of step {Offer.Step}!";

            if (terms.Step.SessionId != SessionId)
                return $"The contract terms are of the session '{terms.Step.SessionId}', not of this one!";

            if (terms.Step.EVSEId != Request.EVSEId.ToString())
                return $"The contract terms are of the EVSE '{terms.Step.EVSEId}', not of '{Request.EVSEId}'!";

            if (!terms.Exchanges.Any(exchange => exchange.MasterPublicKey == Request.Exchange))
                return $"The contract terms do not name the exchange '{Request.Exchange}' of the driver's coins!";

            if (Offer.Step > 1)
            {

                if (startValue is null)
                    return $"Step {Offer.Step} is offered before the station gave the signed meter value at the start!";

                if (!startValue.Equals(terms.Step.StartMeterValue))
                    return $"Step {Offer.Step} names another signed meter value at the start than the station gave!";

            }

            if (!terms.TryVerify(Station,
                                 PriceStatements,
                                 lastStep,
                                 MeterValueVerifier,
                                 out Verified,
                                 out error,
                                 payURI))
                return error;

            if (Request.Cap.HasValue && offeredTotal + terms.Amount > Request.Cap.Value)
            {
                Verified = null;
                return $"The offers of the session would cost {EVTalerAmounts.Write(offeredTotal + terms.Amount, terms.Currency)} {terms.Currency}, more than the cap of {EVTalerAmounts.Write(Request.Cap.Value, terms.Currency)} {terms.Currency}!";
            }

            return null;

        }

        #endregion


        public override String ToString()
            => $"Offers of {SessionId} at {Request.EVSEId}";

    }

}

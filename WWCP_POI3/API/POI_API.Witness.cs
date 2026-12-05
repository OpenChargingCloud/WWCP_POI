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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Witness HTTP endpoints on <see cref="POI_API"/> when <see cref="WitnessService"/> is attached
    /// (SPECIFICATION.md, sections 10.2 and 14.6):
    /// GET  ~/witness/journal                     the durable checkpoint witness journal entries
    /// POST ~/witness/pricePublicationReceipts    retrieve a public price statement + station proof and issue a receipt
    /// </summary>
    public partial class POI_API
    {

        #region Properties

        /// <summary>
        /// Optional independent witness service served by this API instance.
        /// </summary>
        public RoamingNetworkWitnessService?  WitnessService    { get; set; }

        #endregion


        #region (private) RegisterWitnessURLTemplates()

        private void RegisterWitnessURLTemplates()
        {

            var witnessPath = HTTPPath.Root + "witness";

            #region GET ~/witness/journal

            AddHandler(witnessPath + "/journal",
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => Task.FromResult(

                           WitnessService?.Journal is not RoamingNetworkWitnessJournal journal
                               ? ErrorResponse(request, HTTPStatusCode.NotFound, "No checkpoint witness journal is served here!")
                               : JSONResponse(request,
                                              HTTPStatusCode.OK,
                                              new JObject(new JProperty("entries", new JArray(journal.Entries.Select(entry => entry.ToJSON())))))

                       ));

            AddReadPreflight(witnessPath + "/journal");

            #endregion

            #region POST ~/witness/pricePublicationReceipts

            AddHandler(witnessPath + "/pricePublicationReceipts",
                       HTTPMethod:    HTTPMethod.POST,
                       HTTPDelegate:  async request => {

                           if (WitnessService is not RoamingNetworkWitnessService witness ||
                               witness.PublicationSigner is null)
                           {
                               return ErrorResponse(request, HTTPStatusCode.NotFound, "No price-publication witness is served here!");
                           }

                           if (!TryReadJSON(request, out var json))
                               return ErrorResponse(request, HTTPStatusCode.BadRequest, "The request must contain a JSON object!");

                           if (!RoamingNetwork_Id.TryParse(json[PropertyKeys.RoamingNetworkId]?.Value<String>() ?? "", out var roamingNetworkId))
                               return ErrorResponse(request, HTTPStatusCode.BadRequest, "Missing or invalid roamingNetworkId!");

                           if (!EVSE_Id.TryParse(json[PropertyKeys.EVSEId]?.Value<String>() ?? "", out var evseId))
                               return ErrorResponse(request, HTTPStatusCode.BadRequest, "Missing or invalid EVSEId!");

                           var publicSourceURL = json["publicSourceURL"]?.Value<String>();

                           if (String.IsNullOrWhiteSpace(publicSourceURL))
                               return ErrorResponse(request, HTTPStatusCode.BadRequest, "Missing publicSourceURL!");

                           ChargingTariff_Id? chargingTariffId = null;

                           if (json["chargingTariffId"] is JToken tariffToken)
                           {
                               if (tariffToken.Type != JTokenType.String ||
                                   !ChargingTariff_Id.TryParse(tariffToken.Value<String>() ?? "", out var parsedTariffId))
                               {
                                   return ErrorResponse(request, HTTPStatusCode.BadRequest, "Invalid chargingTariffId!");
                               }
                               chargingTariffId = parsedTariffId;
                           }

                           var (issued, errorResponse) = await witness.IssuePricePublicationReceiptAsync(
                                                             roamingNetworkId,
                                                             evseId,
                                                             publicSourceURL,
                                                             chargingTariffId
                                                         );

                           return issued is not null
                                      ? JSONResponse (request, HTTPStatusCode.Created,             issued.ToJSON())
                                      : ErrorResponse(request, HTTPStatusCode.UnprocessableEntity, errorResponse ?? "Could not issue price publication receipt!");

                       });

            AddReadPreflight(witnessPath + "/pricePublicationReceipts", HTTPMethod.POST);

            #endregion

        }

        #endregion

    }

}

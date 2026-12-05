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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// Curator-signed trust and witness discovery lists served by <see cref="POI_API"/>
    /// (SPECIFICATION.md, section 13.4):
    /// GET ~/trustLists                 all published discovery lists, ordered by issuer.id
    /// GET ~/trustLists/{issuerId}      the latest published discovery list of one curator
    /// </summary>
    public partial class POI_API
    {

        #region Data

        private readonly ConcurrentDictionary<String, TrustList> trustLists = new (StringComparer.Ordinal);

        #endregion

        #region Methods

        /// <summary>
        /// Publish or update a curator-signed <see cref="TrustList"/> on this API instance.
        /// </summary>
        public void SetTrustList(TrustList List)
        {
            ArgumentNullException.ThrowIfNull(List);
            trustLists[List.Issuer.Id] = List;
        }

        /// <summary>
        /// Remove a curator's published <see cref="TrustList"/>, if present.
        /// </summary>
        public Boolean RemoveTrustList(String IssuerId)
            => trustLists.TryRemove(IssuerId, out _);

        /// <summary>
        /// Try to look up a published <see cref="TrustList"/> by curator <paramref name="IssuerId"/>.
        /// </summary>
        public Boolean TryGetTrustList(String IssuerId, out TrustList? List)
            => trustLists.TryGetValue(IssuerId, out List);

        #endregion

        #region (private) RegisterTrustListURLTemplates()

        private void RegisterTrustListURLTemplates()
        {

            var basePath = HTTPPath.Root + "trustLists";

            #region GET ~/trustLists

            AddHandler(basePath,
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => Task.FromResult(
                           JSONResponse(
                               request,
                               HTTPStatusCode.OK,
                               new JObject(
                                   new JProperty("trustLists",
                                       new JArray(trustLists.Values.
                                                             OrderBy(list => list.Issuer.Id, StringComparer.Ordinal).
                                                             Select (list => list.JSON.DeepClone())))
                               ))
                       ));

            AddReadPreflight(basePath);

            #endregion

            #region GET ~/trustLists/{issuerId}

            AddHandler(basePath + "/{issuerId}",
                       HTTPMethod:    HTTPMethod.GET,
                       HTTPDelegate:  request => {

                           var issuerId = Uri.UnescapeDataString(request.ParsedURLParameters[0]);

                           if (!trustLists.TryGetValue(issuerId, out var list))
                               return Task.FromResult(ErrorResponse(request, HTTPStatusCode.NotFound, $"Unknown trust list curator '{issuerId}'!"));

                           return Task.FromResult(JSONResponse(request, HTTPStatusCode.OK, (JObject) list.JSON.DeepClone()));

                       });

            AddReadPreflight(basePath + "/{issuerId}");

            #endregion

        }

        #endregion

    }

}

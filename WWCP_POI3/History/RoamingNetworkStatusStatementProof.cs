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
    /// A proof that a status statement is one of the status statements a checkpoint names (SPECIFICATION.md, section 12.6):
    /// the statement with the index and the audit path of its digest in the tree of the checkpoint.
    /// </summary>
    public sealed class RoamingNetworkStatusStatementProof
    {

        #region Data

        /// <summary>
        /// The JSON-LD context of the object.
        /// </summary>
        public const String JSONLDContext = "https://open.charging.cloud/contexts/wwcp/roamingNetwork/statusStatementProof/v1";

        #endregion

        #region Properties

        #region (static) class PropertyKeys

        public static class PropertyKeys
        {
            public const String  Context          = "@context";
            public const String  CheckpointId     = "checkpointId";
            public const String  StatusStatement  = "statusStatement";
            public const String  Index            = "@index";
            public const String  Size             = "@size";
            public const String  AuditPath        = "@auditPath";
        }

        #endregion

        /// <summary>
        /// The checkpoint the status statement is proved to be named by.
        /// </summary>
        public RoamingNetworkCheckpoint_Id    CheckpointId       { get; }

        /// <summary>
        /// The status statement.
        /// </summary>
        public RoamingNetworkStatusStatement  StatusStatement    { get; }

        /// <summary>
        /// The index of the leaf of the status statement.
        /// </summary>
        public UInt64                         Index              { get; }

        /// <summary>
        /// The number of status statements of the checkpoint.
        /// </summary>
        public UInt64                         Size               { get; }

        /// <summary>
        /// The audit path of the leaf, from the bottom up.
        /// </summary>
        public ImmutableArray<Byte[]>         AuditPath          { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Create a proof of a status statement.
        /// </summary>
        public RoamingNetworkStatusStatementProof(RoamingNetworkCheckpoint_Id    CheckpointId,
                                                  RoamingNetworkStatusStatement  StatusStatement,
                                                  UInt64                         Index,
                                                  UInt64                         Size,
                                                  IEnumerable<Byte[]>            AuditPath)
        {

            ArgumentNullException.ThrowIfNull(StatusStatement);

            this.CheckpointId     = CheckpointId;
            this.StatusStatement  = StatusStatement;
            this.Index            = Index;
            this.Size             = Size;
            this.AuditPath        = [ .. AuditPath ];

        }

        #endregion


        #region Verify(Checkpoint, out ErrorResponse)

        /// <summary>
        /// Whether this proof proves its status statement to be named by the given checkpoint.
        /// </summary>
        public Boolean Verify(RoamingNetworkCheckpoint          Checkpoint,
                              [NotNullWhen(false)] out String?  ErrorResponse)
        {

            if (Checkpoint.Id != CheckpointId)
            {
                ErrorResponse = $"The proof is for the checkpoint '{CheckpointId}', not for '{Checkpoint.Id}'!";
                return false;
            }

            if (Checkpoint.RoamingNetworkId != StatusStatement.RoamingNetworkId)
            {
                ErrorResponse = $"The status statement is one of the roaming network '{StatusStatement.RoamingNetworkId}', the checkpoint of '{Checkpoint.RoamingNetworkId}'!";
                return false;
            }

            if (Checkpoint.StatusStatementsSize != Size || Checkpoint.StatusStatementsRoot is null)
            {
                ErrorResponse = $"The checkpoint names {Checkpoint.StatusStatementsSize} status statements, not {Size}!";
                return false;
            }

            if (!POIMerkleTree.TryCalculateRootOfLeafHash(Checkpoint.IdentificationHash,
                                                          POIMerkleTree.LeafHash(Checkpoint.IdentificationHash, StatusStatement.Leaf),
                                                          Index,
                                                          Size,
                                                          AuditPath,
                                                          out var root))
            {
                ErrorResponse = "The audit path does not fit the index and the number of status statements!";
                return false;
            }

            if (Convert.ToHexStringLower(root) != Checkpoint.StatusStatementsRoot)
            {
                ErrorResponse = "The proof does not lead to the status statements of the checkpoint!";
                return false;
            }

            if (StatusStatement.SignedAt > Checkpoint.CreatedAt)
            {
                ErrorResponse = $"Status statement '{StatusStatement.Digest}' was signed after checkpoint '{Checkpoint.Id}' was created!";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        #endregion


        #region (static) TryParse(Text / JSON, out Proof, out ErrorResponse)

        public static Boolean TryParse(String                                                        Text,
                                       [NotNullWhen(true)]  out RoamingNetworkStatusStatementProof?  Proof,
                                       [NotNullWhen(false)] out String?                              ErrorResponse)
        {

            Proof = null;

            try
            {

                if (POIJSON.Read(Text) is not JObject json)
                {
                    ErrorResponse = "The given JSON text must be a JSON object!";
                    return false;
                }

                return TryParse(json, out Proof, out ErrorResponse);

            }
            catch (Exception e)
            {
                ErrorResponse = e.Message;
                return false;
            }

        }

        public static Boolean TryParse(JObject                                                       JSON,
                                       [NotNullWhen(true)]  out RoamingNetworkStatusStatementProof?  Proof,
                                       [NotNullWhen(false)] out String?                              ErrorResponse)
        {

            Proof = null;

            try
            {

                foreach (var property in JSON.Properties())
                    if (property.Name is not (PropertyKeys.Context or
                                              PropertyKeys.CheckpointId or
                                              PropertyKeys.StatusStatement or
                                              PropertyKeys.Index or
                                              PropertyKeys.Size or
                                              PropertyKeys.AuditPath))
                    {
                        ErrorResponse = $"Unknown property '{property.Name}' of a proof of a status statement!";
                        return false;
                    }

                if (JSON[PropertyKeys.Context] is JToken context &&
                    !(context.Type == JTokenType.String && context.Value<String>() == JSONLDContext))
                {
                    ErrorResponse = $"The JSON-LD context of the proof of a status statement must be '{JSONLDContext}'!";
                    return false;
                }

                if (JSON[PropertyKeys.CheckpointId]?.Type != JTokenType.String ||
                    JSON[PropertyKeys.CheckpointId]!.Value<String>() is not String cpText ||
                    !RoamingNetworkCheckpoint_Id.TryParse(cpText, out var checkpointId) ||
                    checkpointId.ToString() != cpText)
                {
                    ErrorResponse = "Missing or invalid checkpoint identification!";
                    return false;
                }

                if (JSON[PropertyKeys.StatusStatement] is not JObject statusStatementJSON)
                {
                    ErrorResponse = "A proof of a status statement needs its status statement!";
                    return false;
                }

                if (!RoamingNetworkStatusStatement.TryParse(statusStatementJSON, out var statusStatement, out var statusStatementError))
                {
                    ErrorResponse = "Invalid status statement of the proof: " + statusStatementError;
                    return false;
                }

                if (JSON[PropertyKeys.Index]     is not JValue { Type: JTokenType.Integer } index || index.AsDecimal() < 0 || index.AsDecimal() > RoamingNetworkStatusStatement.MaxSequence ||
                    JSON[PropertyKeys.Size]      is not JValue { Type: JTokenType.Integer } size  || size. AsDecimal() < 1 || size. AsDecimal() > RoamingNetworkStatusStatement.MaxSequence ||
                    JSON[PropertyKeys.AuditPath] is not JArray auditPath)
                {
                    ErrorResponse = "A proof needs @index, @size and @auditPath!";
                    return false;
                }

                var expectedHashBytes = ETag.DigestLength(checkpointId.HashAlgorithm);
                var hashes            = new List<Byte[]>(auditPath.Count);

                foreach (var item in auditPath)
                {
                    if (item.Type != JTokenType.String ||
                        item.Value<String>() is not String hex ||
                        hex.Length != 2 * expectedHashBytes ||
                        hex.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0)
                    {
                        ErrorResponse = "Every @auditPath entry of a proof of a status statement must be lowercase hexadecimal digits of the checkpoint hash!";
                        return false;
                    }

                    hashes.Add(Convert.FromHexString(hex));
                }

                Proof = new RoamingNetworkStatusStatementProof(checkpointId,
                                                               statusStatement,
                                                               index.Value<UInt64>(),
                                                               size.Value<UInt64>(),
                                                               hashes);

                ErrorResponse = null;
                return true;

            }
            catch (Exception e)
            {
                Proof          = null;
                ErrorResponse  = "Invalid proof of a status statement: " + e.Message;
                return false;
            }

        }

        #endregion

        #region ToJSON(Embedded = false, CustomStatusStatementProofSerializer = null)

        public JObject ToJSON(Boolean                                                               Embedded                               = false,
                              CustomJObjectSerializerDelegate<RoamingNetworkStatusStatementProof>?  CustomStatusStatementProofSerializer   = null)
        {

            var json = JSONObject.Create(

                           !Embedded
                               ? new JProperty(PropertyKeys.Context,          JSONLDContext)
                               : null,

                                 new JProperty(PropertyKeys.CheckpointId,     CheckpointId.ToString()),
                                 new JProperty(PropertyKeys.StatusStatement,  StatusStatement.ToJSON(Embedded: true)),
                                 new JProperty(PropertyKeys.Index,            Index),
                                 new JProperty(PropertyKeys.Size,             Size),
                                 new JProperty(PropertyKeys.AuditPath,        new JArray(AuditPath.Select(hash => Convert.ToHexStringLower(hash))))

                       );

            return CustomStatusStatementProofSerializer is not null
                       ? CustomStatusStatementProofSerializer(this, json)
                       : json;

        }

        #endregion

    }

}

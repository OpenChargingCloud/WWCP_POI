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
    /// One step from <c>roamingNetwork</c> down into an ancestor entity for a general proof of absence
    /// (SPECIFICATION.md, sections 8.4 and 14.12).
    /// </summary>
    public sealed record AbsencePathStep(String  ChildArray,
                                         String  Id);

    /// <summary>
    /// Indicates that an ancestor step along <see cref="VerifiedAbsenceProof.Path"/> was itself proven absent.
    /// </summary>
    public sealed record ProvenAncestorAbsence(Int32   Depth,
                                               String  ChildArray,
                                               String  TargetId,
                                               String  ProofForm);

    /// <summary>
    /// How one target spelling in <see cref="VerifiedAbsenceProof.TargetIds"/> was proven absent.
    /// </summary>
    public sealed record TargetAbsenceResolution(String   TargetId,
                                                 String   ProofForm,
                                                 Int32    ArraySize    = 0,
                                                 String?  LowerBoundId = null,
                                                 String?  UpperBoundId = null);


    public sealed partial class RoamingNetworkEffectiveTree
    {

        /// <summary>
        /// Build a compact <see cref="RoamingNetworkProof"/> proving that every spelling in <paramref name="TargetIds"/>
        /// is absent in <paramref name="ChildArray"/> under <paramref name="Path"/> (or that an ancestor on
        /// <paramref name="Path"/> is itself absent; SPECIFICATION.md, sections 8.4 and 14.12).
        /// </summary>
        public Boolean TryGetAbsenceProof(IReadOnlyList<AbsencePathStep>?                    Path,
                                          String                                             ChildArray,
                                          IReadOnlyList<String>                              TargetIds,
                                          [NotNullWhen(true)]  out RoamingNetworkProof?      Proof,
                                          [NotNullWhen(false)] out String?                   ErrorResponse,
                                          RoamingNetworkCommit_Id?                           CommitId       = null,
                                          UInt64?                                            Revision       = null,
                                          IEnumerable<RoamingNetworkAttestation>?            Attestations   = null)
        {

            Proof = null;

            if (String.IsNullOrWhiteSpace(ChildArray))
            {
                ErrorResponse = "Absence proof childArray is required!";
                return false;
            }

            var targets = (TargetIds ?? []).Where(t => !String.IsNullOrEmpty(t) && t.Trim() == t).
                                            Distinct(StringComparer.Ordinal).
                                            Order(StringComparer.Ordinal).
                                            ToArray();

            if (targets.Length is < 1 or > 16 || targets.Length != (TargetIds?.Count ?? 0))
            {
                ErrorResponse = "Absence proof targetIds must hold 1 to 16 distinct non-empty trimmed strings!";
                return false;
            }

            var fullEffective = RoamingNetwork.ToEffectiveContentJSON();
            var workingCopy   = (JObject) fullEffective.DeepClone();

            if (!POIEffectiveTree.TryDigest(workingCopy,
                                            POIEffectiveTree.RoamingNetworkKind,
                                            HashAlgorithm,
                                            KeepDepth: 12,
                                            "roamingNetwork",
                                            out var rootDigest,
                                            out var rootNode,
                                            out ErrorResponse) ||
                rootNode is null)
            {
                ErrorResponse ??= "Failed to digest effectiveTree!";
                return false;
            }

            var pathSteps = Path ?? [];

            if (!TryBuildPrunedAbsenceSubtree(fullEffective,
                                              rootNode,
                                              POIEffectiveTree.RoamingNetworkKind,
                                              pathSteps,
                                              0,
                                              ChildArray,
                                              targets,
                                              out var prunedNetwork,
                                              out ErrorResponse) ||
                prunedNetwork is null)
            {
                ErrorResponse ??= "Failed to build absence proof!";
                return false;
            }

            if (!POIEffectiveTree.TryDigest((JObject) prunedNetwork.DeepClone(),
                                            POIEffectiveTree.RoamingNetworkKind,
                                            HashAlgorithm,
                                            out var checkDigest,
                                            out ErrorResponse) ||
                !checkDigest.AsSpan().SequenceEqual(rootDigest))
            {
                ErrorResponse ??= "Generated absence proof does not reconstruct the effectiveTree root!";
                return false;
            }

            Proof = new RoamingNetworkProof(
                        HashAlgorithm,
                        prunedNetwork,
                        CommitId,
                        Revision,
                        [ .. (Attestations ?? []).Where(a => a.ETag.Equals(ETag)) ]
                    );
            ErrorResponse = null;
            return true;

        }

        private Boolean TryBuildPrunedAbsenceSubtree(JObject                           FullEntity,
                                                     POITreeNode                       Node,
                                                     String                            CurrentKind,
                                                     IReadOnlyList<AbsencePathStep>    Path,
                                                     Int32                             StepIndex,
                                                     String                            FinalChildArray,
                                                     String[]                          FinalTargets,
                                                     [NotNullWhen(true)]  out JObject? PrunedEntity,
                                                     [NotNullWhen(false)] out String?  ErrorResponse)
        {

            PrunedEntity = null;

            var allowedArrays = POIEffectiveTree.ChildArraysOf(CurrentKind);
            var result        = (JObject) Node.Skeleton.DeepClone();

            if (StepIndex < Path.Count)
            {
                var step = Path[StepIndex];
                if (step is null || String.IsNullOrEmpty(step.Id) || !allowedArrays.Contains(step.ChildArray))
                {
                    ErrorResponse = $"Unknown child array '{step?.ChildArray}' on kind '{(CurrentKind.Length == 0 ? "roamingNetwork" : CurrentKind)}'!";
                    return false;
                }

                // Empty child array -> omitted on skeleton already; ancestor is absent!
                if (!FullEntity.TryGetValue(step.ChildArray, out var rawChildren) || rawChildren is not JArray fullArr || fullArr.Count == 0)
                {
                    PrunedEntity  = result;
                    ErrorResponse = null;
                    return true;
                }

                var treeArray = Node.Arrays[step.ChildArray];
                var idTexts   = fullArr.OfType<JObject>().Select(c => c["@id"]!.Value<String>()!).ToArray();
                var foundIdx  = Array.IndexOf(idTexts, step.Id);

                if (foundIdx >= 0)
                {
                    if (!TryBuildPrunedAbsenceSubtree((JObject) fullArr[foundIdx],
                                                      treeArray.Children![foundIdx],
                                                      step.ChildArray,
                                                      Path,
                                                      StepIndex + 1,
                                                      FinalChildArray,
                                                      FinalTargets,
                                                      out var childPruned,
                                                      out ErrorResponse) ||
                        childPruned is null)
                    {
                        ErrorResponse ??= "Failed to build pruned absence subtree!";
                        return false;
                    }

                    result[step.ChildArray] = Partial(treeArray, [ (foundIdx, childPruned) ]);
                    PrunedEntity  = result;
                    ErrorResponse = null;
                    return true;
                }

                // Ancestor itself is absent -> emit bounding leaves around step.Id!
                var indices = BoundingIndicesOf(idTexts, [ step.Id ]);
                var leaves  = indices.Select(i => (i, SkeletonOrLeafEntity((JObject) fullArr[i], treeArray, i))).ToArray();
                result[step.ChildArray] = Partial(treeArray, leaves);
                PrunedEntity  = result;
                ErrorResponse = null;
                return true;
            }

            if (!allowedArrays.Contains(FinalChildArray))
            {
                ErrorResponse = $"Unknown target child array '{FinalChildArray}' on kind '{(CurrentKind.Length == 0 ? "roamingNetwork" : CurrentKind)}'!";
                return false;
            }

            // Empty child array -> omitted on skeleton already!
            if (!FullEntity.TryGetValue(FinalChildArray, out var rawFinal) || rawFinal is not JArray finalArr || finalArr.Count == 0)
            {
                PrunedEntity  = result;
                ErrorResponse = null;
                return true;
            }

            var finalIds = finalArr.OfType<JObject>().Select(c => c["@id"]!.Value<String>()!).ToArray();
            foreach (var t in FinalTargets)
            {
                if (Array.IndexOf(finalIds, t) >= 0)
                {
                    ErrorResponse = $"Target '{t}' is present in '{FinalChildArray}' and cannot be proven absent!";
                    return false;
                }
            }

            var finalTreeArray = Node.Arrays[FinalChildArray];
            var boundIndices   = BoundingIndicesOf(finalIds, FinalTargets);
            var boundLeaves    = boundIndices.Select(i => (i, SkeletonOrLeafEntity((JObject) finalArr[i], finalTreeArray, i))).ToArray();

            result[FinalChildArray] = Partial(finalTreeArray, boundLeaves);
            PrunedEntity  = result;
            ErrorResponse = null;
            return true;

        }

        private static JObject SkeletonOrLeafEntity(JObject       FullChild,
                                                    POITreeArray  TreeArray,
                                                    Int32         Index)
            => TreeArray.Children is not null && Index < TreeArray.Children.Count
                   ? (JObject) TreeArray.Children[Index].Skeleton.DeepClone()
                   : (JObject) FullChild.DeepClone();

        internal static Int32[] BoundingIndicesOf(String[]  SortedIds,
                                                  String[]  Targets)
        {
            var indices = new SortedSet<Int32>();
            foreach (var target in Targets)
            {
                var pos = 0;
                while (pos < SortedIds.Length && String.CompareOrdinal(SortedIds[pos], target) < 0)
                    pos++;

                if (pos == 0)
                    indices.Add(0);
                else if (pos == SortedIds.Length)
                    indices.Add(SortedIds.Length - 1);
                else
                {
                    indices.Add(pos - 1);
                    indices.Add(pos);
                }
            }
            return [ .. indices ];
        }

    }


    /// <summary>
    /// Verified proof of absence of one or more target entity identifications in an ordinal-sorted <c>effectiveTree</c>
    /// child array (SPECIFICATION.md, sections 8.4 and 14.12).
    /// </summary>
    public sealed record VerifiedAbsenceProof(String                                  RoamingNetworkId,
                                              String                                  TrustSource,
                                              ETag                                    RootETag,
                                              RoamingNetworkCommit_Id?                CommitId,
                                              UInt64?                                 Revision,
                                              ImmutableArray<AbsencePathStep>         Path,
                                              String                                  ChildArray,
                                              ImmutableArray<String>                  TargetIds,
                                              ProvenAncestorAbsence?                  AbsentAncestor,
                                              ImmutableArray<TargetAbsenceResolution> Resolutions)
    {

        public static Boolean TryVerify(RoamingNetworkTrustAnchor                   TrustAnchor,
                                        RoamingNetworkProof                         Proof,
                                        IReadOnlyList<AbsencePathStep>?             Path,
                                        String                                      ChildArray,
                                        IReadOnlyList<String>                       TargetIds,
                                        [NotNullWhen(true)]  out VerifiedAbsenceProof? Verified,
                                        [NotNullWhen(false)] out String?            ErrorResponse,
                                        DateTimeOffset?                             At = null)
        {
            Verified = null;

            if (!Proof.TryVerify(TrustAnchor, out var verification, out ErrorResponse, At ?? Timestamp.Now))
                return false;

            return TryVerifyStructure(
                       TrustAnchor.Id.ToString(),
                       "attestation",
                       verification.ETag,
                       Proof,
                       Path,
                       ChildArray,
                       TargetIds,
                       out Verified,
                       out ErrorResponse
                   );
        }

        public static Boolean TryVerify(RoamingNetworkTrustContext                  TrustContext,
                                        RoamingNetworkProof                         Proof,
                                        IReadOnlyList<AbsencePathStep>?             Path,
                                        String                                      ChildArray,
                                        IReadOnlyList<String>                       TargetIds,
                                        [NotNullWhen(true)]  out VerifiedAbsenceProof? Verified,
                                        [NotNullWhen(false)] out String?            ErrorResponse)
        {
            Verified = null;

            if (!Proof.TryVerify(TrustContext, out var verification, out ErrorResponse))
                return false;

            return TryVerifyStructure(
                       TrustContext.RoamingNetworkId.ToString(),
                       "attestation",
                       verification.ETag,
                       Proof,
                       Path,
                       ChildArray,
                       TargetIds,
                       out Verified,
                       out ErrorResponse
                   );
        }

        public static Boolean TryVerifyAgainstETag(String                                      ExpectedRoamingNetworkId,
                                                   ETag                                        ExpectedEffectiveTreeETag,
                                                   RoamingNetworkProof                         Proof,
                                                   IReadOnlyList<AbsencePathStep>?             Path,
                                                   String                                      ChildArray,
                                                   IReadOnlyList<String>                       TargetIds,
                                                   [NotNullWhen(true)]  out VerifiedAbsenceProof? Verified,
                                                   [NotNullWhen(false)] out String?            ErrorResponse)
        {
            Verified = null;

            if (ExpectedEffectiveTreeETag.Format != ETagFormat.EffectiveTree)
            {
                ErrorResponse = "Expected ETag for absence proof must be an effectiveTree ETag!";
                return false;
            }

            if (!Proof.TryCalculateETag(out var actualETag, out ErrorResponse))
                return false;

            if (!actualETag.Equals(ExpectedEffectiveTreeETag))
            {
                ErrorResponse = $"Absence proof leads to '{actualETag}', not '{ExpectedEffectiveTreeETag}'!";
                return false;
            }

            if (Proof.RoamingNetwork[RoamingNetwork.BasePropertyKeys.Id] is JToken { Type: not JTokenType.String })
            {
                ErrorResponse = $"Absence proof roamingNetwork '@id' does not match '{ExpectedRoamingNetworkId}'!";
                return false;
            }

            var givenRnId = Proof.RoamingNetwork[RoamingNetwork.BasePropertyKeys.Id]?.Value<String>();
            if (givenRnId != ExpectedRoamingNetworkId)
            {
                ErrorResponse = $"Absence proof names roaming network '{givenRnId}', expected '{ExpectedRoamingNetworkId}'!";
                return false;
            }

            return TryVerifyStructure(
                       ExpectedRoamingNetworkId,
                       "checkpoint-etag",
                       actualETag,
                       Proof,
                       Path,
                       ChildArray,
                       TargetIds,
                       out Verified,
                       out ErrorResponse
                   );
        }

        private static Boolean TryVerifyStructure(String                                      RoamingNetworkId,
                                                  String                                      TrustSource,
                                                  ETag                                        RootETag,
                                                  RoamingNetworkProof                         Proof,
                                                  IReadOnlyList<AbsencePathStep>?             Path,
                                                  String                                      ChildArray,
                                                  IReadOnlyList<String>                       TargetIds,
                                                  [NotNullWhen(true)]  out VerifiedAbsenceProof? Verified,
                                                  [NotNullWhen(false)] out String?            ErrorResponse)
        {

            Verified = null;

            if (String.IsNullOrWhiteSpace(ChildArray))
            {
                ErrorResponse = "Absence proof childArray is required!";
                return false;
            }

            var targets = (TargetIds ?? []).Where(t => !String.IsNullOrEmpty(t) && t.Trim() == t).
                                            Distinct(StringComparer.Ordinal).
                                            Order(StringComparer.Ordinal).
                                            ToImmutableArray();

            if (targets.Length is < 1 or > 16 || targets.Length != (TargetIds?.Count ?? 0))
            {
                ErrorResponse = "Absence proof targetIds must hold 1 to 16 distinct non-empty trimmed strings!";
                return false;
            }

            var pathSteps   = (Path ?? []).ToImmutableArray();
            var currentObj  = Proof.RoamingNetwork;
            var currentKind = POIEffectiveTree.RoamingNetworkKind;

            for (var depth = 0; depth < pathSteps.Length; depth++)
            {
                var step          = pathSteps[depth];
                var allowedArrays = POIEffectiveTree.ChildArraysOf(currentKind);

                if (step is null || String.IsNullOrEmpty(step.Id) || step.Id.Trim() != step.Id || !allowedArrays.Contains(step.ChildArray))
                {
                    ErrorResponse = $"Unknown child array '{step?.ChildArray}' at path depth {depth}!";
                    return false;
                }

                if (TryFindPresentChild(currentObj, step.ChildArray, step.Id, out var childEntity, out var presentError))
                {
                    currentObj  = childEntity!;
                    currentKind = step.ChildArray;
                    continue;
                }

                if (presentError is not null)
                {
                    ErrorResponse = presentError;
                    return false;
                }

                if (TryCheckArrayAbsence(currentObj, step.ChildArray, [ step.Id ], out var ancResolutions, out _))
                {
                    // Validate remaining declared childArray kind chain statically so bogus final childArray names still fail!
                    var walkKind = step.ChildArray;
                    for (var rem = depth + 1; rem < pathSteps.Length; rem++)
                    {
                        var nextStep = pathSteps[rem];
                        if (nextStep is null || String.IsNullOrEmpty(nextStep.Id) || !POIEffectiveTree.ChildArraysOf(walkKind).Contains(nextStep.ChildArray))
                        {
                            ErrorResponse = $"Unknown child array '{nextStep?.ChildArray}' at path depth {rem}!";
                            return false;
                        }

                        if (nextStep.Id.Trim() != nextStep.Id)
                        {
                            ErrorResponse = "Invalid absence proof path step!";
                            return false;
                        }

                        walkKind = nextStep.ChildArray;
                    }

                    if (!POIEffectiveTree.ChildArraysOf(walkKind).Contains(ChildArray))
                    {
                        ErrorResponse = $"Unknown target child array '{ChildArray}'!";
                        return false;
                    }

                    Verified = new VerifiedAbsenceProof(
                        RoamingNetworkId,
                        TrustSource,
                        RootETag,
                        Proof.CommitId,
                        Proof.Revision,
                        pathSteps,
                        ChildArray,
                        targets,
                        new ProvenAncestorAbsence(depth, step.ChildArray, step.Id, ancResolutions[0].ProofForm),
                        []
                    );
                    ErrorResponse = null;
                    return true;
                }

                ErrorResponse = $"Ancestor '{step.Id}' in '{step.ChildArray}' is neither present nor proven absent!";
                return false;
            }

            if (!POIEffectiveTree.ChildArraysOf(currentKind).Contains(ChildArray))
            {
                ErrorResponse = $"Unknown target child array '{ChildArray}'!";
                return false;
            }

            if (!TryCheckArrayAbsence(currentObj, ChildArray, targets, out var resolutions, out ErrorResponse))
                return false;

            Verified = new VerifiedAbsenceProof(
                RoamingNetworkId,
                TrustSource,
                RootETag,
                Proof.CommitId,
                Proof.Revision,
                pathSteps,
                ChildArray,
                targets,
                null,
                resolutions
            );
            ErrorResponse = null;
            return true;

        }

        private static Boolean TryFindPresentChild(JObject       Parent,
                                                   String        ChildArray,
                                                   String        ChildId,
                                                   out JObject?  ChildEntity,
                                                   out String?   StructuralError)
        {
            ChildEntity     = null;
            StructuralError = null;

            if (!Parent.TryGetValue(ChildArray, out var arrToken))
                return false;

            if (arrToken is JArray complete)
            {
                String? prevId = null;
                foreach (var item in complete)
                {
                    if (item is not JObject obj || obj["@id"]?.Type != JTokenType.String)
                    {
                        StructuralError = $"Invalid element in complete child array '{ChildArray}'!";
                        return false;
                    }
                    var id = obj["@id"]!.Value<String>()!;
                    if (prevId is not null && String.CompareOrdinal(prevId, id) >= 0)
                    {
                        StructuralError = $"Complete child array '{ChildArray}' is not in strict ordinal @id order!";
                        return false;
                    }
                    prevId = id;
                    if (id == ChildId)
                        ChildEntity = obj;
                }
                return ChildEntity is not null;
            }

            if (arrToken is JObject partial && partial.TryGetValue(POIEffectiveTree.LeavesProperty, out var leavesToken) && leavesToken is JArray leaves)
            {
                String? prevId = null;
                Int64   prevIx = -1;
                foreach (var leafToken in leaves)
                {
                    if (leafToken is not JObject leafObj ||
                        leafObj[POIEffectiveTree.IndexProperty] is not JValue { Type: JTokenType.Integer } ixVal ||
                        leafObj[POIEffectiveTree.EntityProperty] is not JObject entityObj ||
                        entityObj["@id"]?.Type != JTokenType.String)
                    {
                        StructuralError = $"Invalid leaf in partial child array '{ChildArray}'!";
                        return false;
                    }
                    var ix = ixVal.Value<Int64>();
                    var id = entityObj["@id"]!.Value<String>()!;
                    if (ix <= prevIx || (prevId is not null && String.CompareOrdinal(prevId, id) >= 0))
                    {
                        StructuralError = $"Partial child array '{ChildArray}' leaves are not in strict index and ordinal @id order!";
                        return false;
                    }
                    prevIx = ix;
                    prevId = id;
                    if (id == ChildId)
                        ChildEntity = entityObj;
                }
                return ChildEntity is not null;
            }

            return false;
        }

        private static Boolean TryCheckArrayAbsence(JObject                                            Parent,
                                                    String                                             ChildArray,
                                                    IReadOnlyList<String>                              Targets,
                                                    out ImmutableArray<TargetAbsenceResolution>        Resolutions,
                                                    [NotNullWhen(false)] out String?                   ErrorResponse)
        {

            Resolutions = [];

            // Case 1: Omitted child array == empty (@size == 0)
            if (!Parent.TryGetValue(ChildArray, out var arrToken))
            {
                Resolutions   = [ .. Targets.Select(t => new TargetAbsenceResolution(t, "empty-array", 0)) ];
                ErrorResponse = null;
                return true;
            }

            // Case 2: Complete JArray
            if (arrToken is JArray complete)
            {
                var ids    = new List<String>(complete.Count);
                String? pr = null;
                foreach (var item in complete)
                {
                    if (item is not JObject obj || obj["@id"]?.Type != JTokenType.String)
                    {
                        ErrorResponse = $"Invalid element in complete child array '{ChildArray}'!";
                        return false;
                    }
                    var id = obj["@id"]!.Value<String>()!;
                    if (pr is not null && String.CompareOrdinal(pr, id) >= 0)
                    {
                        ErrorResponse = $"Complete child array '{ChildArray}' is not in strict ordinal @id order!";
                        return false;
                    }
                    pr = id;
                    ids.Add(id);
                }

                var idSet = ids.ToHashSet(StringComparer.Ordinal);
                foreach (var t in Targets)
                {
                    if (idSet.Contains(t))
                    {
                        ErrorResponse = $"Target '{t}' is present in complete child array '{ChildArray}'!";
                        return false;
                    }
                }

                Resolutions   = [ .. Targets.Select(t => new TargetAbsenceResolution(t, "complete-array", complete.Count)) ];
                ErrorResponse = null;
                return true;
            }

            // Case 3: Partial object { @size, @leaves }
            if (arrToken is JObject partial && partial.TryGetValue(POIEffectiveTree.LeavesProperty, out var leavesToken) && leavesToken is JArray leaves)
            {
                if (partial[POIEffectiveTree.SizeProperty] is not JValue { Type: JTokenType.Integer } sizeVal || sizeVal.Value<Int64>() < 1)
                {
                    ErrorResponse = $"Invalid @size on partial child array '{ChildArray}'!";
                    return false;
                }

                var totalSize  = sizeVal.Value<Int64>();
                var parsedList = new List<(Int64 Index, String Id)>(leaves.Count);
                Int64   prevIx = -1;
                String? prevId = null;

                foreach (var leafToken in leaves)
                {
                    if (leafToken is not JObject leafObj ||
                        leafObj[POIEffectiveTree.IndexProperty] is not JValue { Type: JTokenType.Integer } ixVal ||
                        leafObj[POIEffectiveTree.EntityProperty] is not JObject entityObj ||
                        entityObj["@id"]?.Type != JTokenType.String)
                    {
                        ErrorResponse = $"Invalid leaf in partial child array '{ChildArray}'!";
                        return false;
                    }

                    var ix = ixVal.Value<Int64>();
                    var id = entityObj["@id"]!.Value<String>()!;

                    if (ix <= prevIx || ix < 0 || ix >= totalSize || (prevId is not null && String.CompareOrdinal(prevId, id) >= 0))
                    {
                        ErrorResponse = $"Partial child array '{ChildArray}' leaves are not in strict index and ordinal @id order!";
                        return false;
                    }

                    prevIx = ix;
                    prevId = id;
                    parsedList.Add((ix, id));
                }

                var resBuilder = ImmutableArray.CreateBuilder<TargetAbsenceResolution>(Targets.Count);

                foreach (var t in Targets)
                {
                    if (parsedList.Any(l => l.Id == t))
                    {
                        ErrorResponse = $"Target '{t}' is present in partial child array '{ChildArray}'!";
                        return false;
                    }

                    var first = parsedList[0];
                    var last  = parsedList[^1];

                    if (first.Index == 0 && String.CompareOrdinal(t, first.Id) < 0)
                    {
                        resBuilder.Add(new TargetAbsenceResolution(t, "before-first", (Int32) totalSize, UpperBoundId: first.Id));
                        continue;
                    }

                    if (last.Index == totalSize - 1 && String.CompareOrdinal(last.Id, t) < 0)
                    {
                        resBuilder.Add(new TargetAbsenceResolution(t, "after-last", (Int32) totalSize, LowerBoundId: last.Id));
                        continue;
                    }

                    TargetAbsenceResolution? matched = null;
                    for (var k = 0; k + 1 < parsedList.Count; k++)
                    {
                        var left  = parsedList[k];
                        var right = parsedList[k + 1];
                        if (right.Index == left.Index + 1 &&
                            String.CompareOrdinal(left.Id, t) < 0 &&
                            String.CompareOrdinal(t, right.Id) < 0)
                        {
                            matched = new TargetAbsenceResolution(t, "between-adjacent", (Int32) totalSize, LowerBoundId: left.Id, UpperBoundId: right.Id);
                            break;
                        }
                    }

                    if (matched is null)
                    {
                        ErrorResponse = $"Partial child array '{ChildArray}' does not bound target '{t}' between adjacent leaves!";
                        return false;
                    }

                    resBuilder.Add(matched);
                }

                Resolutions   = resBuilder.MoveToImmutable();
                ErrorResponse = null;
                return true;
            }

            // Pruned { @merkleRoot, @size } or malformed
            ErrorResponse = $"Child array '{ChildArray}' is pruned and cannot prove absence!";
            return false;

        }

    }

}

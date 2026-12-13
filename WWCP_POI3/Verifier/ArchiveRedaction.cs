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
    /// Identifies an entity whose personal data is erased from an archive segment (SPECIFICATION.md, section 10.6).
    /// </summary>
    public sealed record ArchiveRedactionTarget(String  EntityType,
                                                String  EntityId);

    /// <summary>
    /// Normalized verification outcome of an unredacted or GDPR-redacted archive segment (SPECIFICATION.md, section 10.6).
    /// </summary>
    public sealed record VerifiedArchiveSegment(UInt32                     Number,
                                                String                     RootId,
                                                String                     EndId,
                                                UInt64                     FromRevision,
                                                UInt64                     ToRevision,
                                                Boolean                    BaseRedacted,
                                                Int32                      TotalCommits,
                                                ImmutableArray<String>     RedactedCommitIds,
                                                ImmutableArray<String>     VerifiedCheckpointIds,
                                                Int32                      ArchivedPriceCheckpointCount,
                                                Int32                      ArchivedStatusCheckpointCount);


    /// <summary>
    /// How many archived statement batches of one kind a segment supplies, how many were read, how many match the root of
    /// a checkpoint given, how many of an authenticated one, and the checkpoints of the batches not given
    /// (WWCP_POI.TS ArchiveVerificationCoverage).
    /// </summary>
    public sealed record ArchiveVerificationCoverage(Int32                   Supplied,
                                                     Int32                   Parsed,
                                                     Int32                   IntegrityVerified,
                                                     Int32                   AuthorityVerified,
                                                     ImmutableArray<String>  MissingCheckpointIds)
    {

        /// <summary>
        /// Return the JSON representation of this coverage.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("supplied",              Supplied),
                    new JProperty("parsed",                Parsed),
                    new JProperty("integrityVerified",     IntegrityVerified),
                    new JProperty("authorityVerified",     AuthorityVerified),
                    new JProperty("missingCheckpointIds",  new JArray(MissingCheckpointIds)));

    }

    /// <summary>
    /// What the checkpoints of a segment prove: the coverage of its archived price and status statements, and the commits,
    /// its base included, no checkpoint proves.
    /// </summary>
    public sealed record ArchiveSegmentCoverage(ArchiveVerificationCoverage  PriceCoverage,
                                                ArchiveVerificationCoverage  StatusCoverage,
                                                ImmutableArray<String>       UncoveredCommitIds);


    /// <summary>
    /// Cryptographically verifiable GDPR redaction and verification of <see cref="RoamingNetworkArchiveSegment"/> JSON
    /// documents (SPECIFICATION.md, sections 10.6, 10.7 point 1, and 12.7 point 1).
    /// </summary>
    public static class ArchiveSegmentRedactor
    {

        /// <summary>
        /// Redact all occurrences of <paramref name="Targets"/> from an <c>archiveSegment/v1</c> JSON document:
        /// replaces <c>base.roamingNetwork</c> with <c>base.prunedRoamingNetwork</c> (preserving the exact
        /// <c>effectiveTree</c> ETag in <c>base.commit.eTags</c>) when any target appears in <c>base</c>, and replaces
        /// <c>changeSet</c>/<c>signatures</c> on commits touching a target with a <c>redacted</c> stub while preserving
        /// <c>@id</c>, <c>revision</c>, <c>eTags</c> and <c>parentIds</c> for checkpoint Merkle verification (10.4).
        /// </summary>
        public static Boolean TryRedact(JObject                              SegmentJSON,
                                        IReadOnlyList<ArchiveRedactionTarget> Targets,
                                        DateTimeOffset                       ErasedAt,
                                        String?                              Reason,
                                        [NotNullWhen(true)]  out JObject?    RedactedSegment,
                                        [NotNullWhen(false)] out String?     ErrorResponse)
        {

            RedactedSegment = null;
            ErrorResponse   = null;

            if (SegmentJSON is null || Targets is null || Targets.Count == 0)
            {
                ErrorResponse = "Archive redaction requires a segment JSON object and at least one target!";
                return false;
            }

            foreach (var t in Targets)
            {
                if (t is null || String.IsNullOrWhiteSpace(t.EntityType) || String.IsNullOrWhiteSpace(t.EntityId) ||
                    t.EntityType.Trim() != t.EntityType || t.EntityId.Trim() != t.EntityId)
                {
                    ErrorResponse = "Invalid archive redaction target!";
                    return false;
                }
            }

            var clone = (JObject) SegmentJSON.DeepClone();

            if (clone["base"] is not JObject baseObj ||
                baseObj["commit"] is not JObject rootCommitObj ||
                !RoamingNetworkCommit.TryParse(rootCommitObj, out var rootCommit, out ErrorResponse))
            {
                ErrorResponse ??= "Invalid base commit in archive segment!";
                return false;
            }

            var targetSet = Targets.Select(t => (t.EntityType, t.EntityId)).ToHashSet();
            var targetIdOnly = Targets.Select(t => t.EntityId).ToHashSet(StringComparer.Ordinal);

            // 1. Redact base.roamingNetwork -> base.prunedRoamingNetwork if base holds full roamingNetwork touching any target
            if (baseObj["roamingNetwork"] is JObject rnJson)
            {
                if (!RoamingNetwork.TryParse(rnJson, out var parsedRn, out ErrorResponse))
                    return false;

                var effTreeTag = rootCommit.ETags.FirstOrDefault(e => e.Format == ETagFormat.EffectiveTree);
                if (!effTreeTag.IsValid)
                {
                    ErrorResponse = "Base commit has no effectiveTree ETag!";
                    return false;
                }

                var effectiveJson = parsedRn.ToEffectiveContentJSON();
                var digestInput   = (JObject) effectiveJson.DeepClone();

                if (!POIEffectiveTree.TryDigest(digestInput,
                                                POIEffectiveTree.RoamingNetworkKind,
                                                effTreeTag.HashAlgorithm,
                                                KeepDepth: 12,
                                                "roamingNetwork",
                                                out _,
                                                out var rootNode,
                                                out ErrorResponse) ||
                    rootNode is null)
                {
                    ErrorResponse ??= "Failed to digest base effectiveTree!";
                    return false;
                }

                var prunedRoot = PruneTargetsFromNode(effectiveJson, rootNode, POIEffectiveTree.RoamingNetworkKind, effTreeTag.HashAlgorithm, targetSet, out var removedInBase);
                if (removedInBase)
                {
                    baseObj.Remove("roamingNetwork");
                    baseObj["hashAlgorithm"]        = effTreeTag.HashAlgorithm.ToText();
                    baseObj["prunedRoamingNetwork"] = prunedRoot;
                }
            }

            // 2. Redact commits whose changeSet touches any target
            if (clone["commits"] is not JArray commitsArr)
            {
                ErrorResponse = "Archive segment commits must be a JSON array!";
                return false;
            }

            var erasedIso = DateTimeOffset.FromUnixTimeMilliseconds(ErasedAt.ToUnixTimeMilliseconds()).ToISO8601();

            for (var i = 0; i < commitsArr.Count; i++)
            {
                if (commitsArr[i] is not JObject commitObj)
                {
                    ErrorResponse = $"Commit {i} in archive segment must be a JSON object!";
                    return false;
                }

                if (commitObj["changeSet"] is not JObject csObj || csObj["changes"] is not JArray changesArr)
                    continue;

                var matchedTargets = new List<ArchiveRedactionTarget>();

                foreach (var ch in changesArr.OfType<JObject>())
                {
                    var eType = ch["entityType"]?.Value<String>();
                    var eId   = ch["entityId"]?.  Value<String>();

                    if (eType is not null && eId is not null && targetSet.Contains((eType, eId)))
                    {
                        matchedTargets.Add(new ArchiveRedactionTarget(eType, eId));
                        continue;
                    }

                    // Also inspect embedded added/removed JSON payloads for any target @id!
                    if (ContainsAnyEntityId(ch["newValue"], targetIdOnly) || ContainsAnyEntityId(ch["oldValue"], targetIdOnly))
                    {
                        foreach (var t in Targets)
                            if (ContainsEntityId(ch["newValue"], t.EntityId) || ContainsEntityId(ch["oldValue"], t.EntityId))
                                matchedTargets.Add(t);
                    }
                }

                if (matchedTargets.Count > 0)
                {
                    var distinctMatched = matchedTargets.Distinct().
                                                         OrderBy(t => t.EntityType, StringComparer.Ordinal).
                                                         ThenBy (t => t.EntityId,   StringComparer.Ordinal).
                                                         ToArray();

                    commitObj.Remove("changeSet");
                    commitObj.Remove("signatures");

                    var redactedMeta = new JObject(
                        new JProperty("erasedAt", erasedIso),
                        new JProperty("entities", new JArray(distinctMatched.Select(t => new JObject(
                            new JProperty("entityType", t.EntityType),
                            new JProperty("entityId",   t.EntityId)
                        ))))
                    );

                    if (!String.IsNullOrWhiteSpace(Reason))
                        redactedMeta["reason"] = Reason.Trim();

                    commitObj["redacted"] = redactedMeta;
                }
            }

            RedactedSegment = clone;
            ErrorResponse   = null;
            return true;

        }

        /// <summary>
        /// Verify an unredacted or GDPR-redacted <c>archiveSegment/v1</c> JSON document, checking base ETag integrity,
        /// commit chain &amp; identification/Merkle integrity against <paramref name="Checkpoints"/>, and any archived
        /// <c>checkpointPriceStatements</c> / <c>checkpointStatusStatements</c> Merkle roots!
        /// </summary>
        public static Boolean TryVerify(JObject                                           SegmentJSON,
                                        IReadOnlyList<RoamingNetworkCheckpoint>?          Checkpoints,
                                        [NotNullWhen(true)]  out VerifiedArchiveSegment?  Verified,
                                        [NotNullWhen(false)] out String?                  ErrorResponse)

            => TryCheck(SegmentJSON, Checkpoints, false, out Verified, out _, out ErrorResponse);


        /// <summary>
        /// Verify the given archive segment as <see cref="TryVerify"/> does; against authenticated checkpoints, each of the
        /// epoch of the segment, and the head of each checkpoint the one of the segment, the first one authenticating its
        /// base directly where the segment begins with the head of an earlier checkpoint (WWCP_POI.TS checkSegment). The
        /// coverage tells which commits and archived statements the checkpoints prove.
        /// </summary>
        internal static Boolean TryCheck(JObject                                           SegmentJSON,
                                         IReadOnlyList<RoamingNetworkCheckpoint>?          Checkpoints,
                                         Boolean                                           Authenticated,
                                         [NotNullWhen(true)]  out VerifiedArchiveSegment?  Verified,
                                         out ArchiveSegmentCoverage?                       Coverage,
                                         [NotNullWhen(false)] out String?                  ErrorResponse)
        {

            Verified      = null;
            Coverage      = null;
            ErrorResponse = null;

            if (SegmentJSON is null ||
                !HistoricalMeterEvidence.Only(SegmentJSON, "An archive segment", out ErrorResponse,
                                              "@context", "info", "base", "commits",
                                              "checkpointPriceStatements", "checkpointStatusStatements"))
            {
                ErrorResponse ??= "Archive segment must be a JSON object!";
                return false;
            }

            if (SegmentJSON["@context"] is JToken ctx &&
                (ctx.Type != JTokenType.String || ctx.Value<String>() != RoamingNetworkArchiveSegment.JSONLDContext))
            {
                ErrorResponse = $"Invalid archive segment @context!";
                return false;
            }

            if (SegmentJSON["info"] is not JObject infoObj ||
                !RoamingNetworkArchiveSegmentInfo.TryParse(infoObj, out var info, out ErrorResponse))
            {
                ErrorResponse ??= "Invalid archive segment info!";
                return false;
            }

            if (SegmentJSON["base"] is not JObject baseObj ||
                baseObj["commit"] is not JObject baseCommitObj ||
                !RoamingNetworkCommit.TryParse(baseCommitObj, out var baseCommit, out ErrorResponse))
            {
                ErrorResponse ??= "Invalid base commit in archive segment!";
                return false;
            }

            if (baseCommit.Id != info.RootId || baseCommit.Revision != info.FromRevision)
            {
                ErrorResponse = "Archive segment base commit does not match info.rootId and info.fromRevision!";
                return false;
            }

            var hasFullRn   = baseObj["roamingNetwork"]       is not null;
            var hasPrunedRn = baseObj["prunedRoamingNetwork"] is not null;

            if (hasFullRn == hasPrunedRn)
            {
                ErrorResponse = "Archive segment base must carry either roamingNetwork or prunedRoamingNetwork!";
                return false;
            }

            if (hasFullRn)
            {
                if (baseObj["roamingNetwork"] is not JObject rnObj ||
                    !RoamingNetwork.TryParse(rnObj, out var rn, out ErrorResponse) ||
                    !rn.MatchesCommitETags(baseCommit.ETags))
                {
                    ErrorResponse ??= "Archive segment base roamingNetwork does not match base commit ETags!";
                    return false;
                }
            }
            else
            {
                var algText = baseObj["hashAlgorithm"]?.Value<String>() ?? "sha256";
                if (!ETagHashAlgorithmExtensions.TryParse(algText, out var hashAlg) ||
                    baseObj["prunedRoamingNetwork"] is not JObject prunedObj ||
                    !POIEffectiveTree.TryDigest((JObject) prunedObj.DeepClone(), POIEffectiveTree.RoamingNetworkKind, hashAlg, out var digest, out ErrorResponse))
                {
                    ErrorResponse ??= "Invalid prunedRoamingNetwork in archive segment base!";
                    return false;
                }

                var computedTag = new ETag(ETagFormat.EffectiveTree, hashAlg, digest);
                if (!baseCommit.ETags.Any(t => t.Equals(computedTag)))
                {
                    ErrorResponse = "Redacted base prunedRoamingNetwork does not reconstruct base commit effectiveTree ETag!";
                    return false;
                }
            }

            if (SegmentJSON["commits"] is not JArray commitsArr || commitsArr.Count == 0 || commitsArr.Count != info.CommitIds.Length)
            {
                ErrorResponse = "Archive segment commits do not match info.commitIds count!";
                return false;
            }

            var redactedCommitIds = ImmutableArray.CreateBuilder<String>();
            var commitLeavesById  = new Dictionary<String, (String CommitId, ImmutableArray<ETag> ETags, UInt64 Revision)>(StringComparer.Ordinal) {
                [baseCommit.Id.ToString()] = (baseCommit.Id.ToString(), baseCommit.ETags, baseCommit.Revision)
            };

            var prevCommitId = baseCommit.Id.ToString();
            var prevRevision = baseCommit.Revision;
            var rnId         = baseCommit.RoamingNetworkId.ToString();

            for (var i = 0; i < commitsArr.Count; i++)
            {
                if (commitsArr[i] is not JObject cObj)
                {
                    ErrorResponse = $"Archive segment commit {i} must be a JSON object!";
                    return false;
                }

                var expectedId = info.CommitIds[i].ToString();

                if (Authenticated &&
                    (cObj["epoch"] is JValue { Type: JTokenType.Integer } epochValue ? epochValue.Value<Int64>() : 1) != baseCommit.Epoch)
                {
                    ErrorResponse = "Archive commits must belong to the same epoch!";
                    return false;
                }

                if (cObj["redacted"] is JObject redObj)
                {
                    if (cObj["changeSet"] is not null || cObj["signatures"] is not null)
                    {
                        ErrorResponse = $"Redacted commit '{expectedId}' must omit changeSet and signatures!";
                        return false;
                    }

                    if (!HistoricalMeterEvidence.Only(cObj, "A redacted archive commit", out ErrorResponse,
                                                      "@context", "@id", "roamingNetworkId", "revision", "epoch", "eTags", "parentIds", "redacted") ||
                        !ValidateRedactedMeta(redObj, out ErrorResponse))
                    {
                        return false;
                    }

                    var cid = cObj["@id"]?.Value<String>();
                    if (cid != expectedId ||
                        cObj["revision"] is not JValue { Type: JTokenType.Integer } revVal || revVal.Value<Int64>() < 1 ||
                        cObj["eTags"] is not JArray etagsArr ||
                        !TryParseETagList(etagsArr, out var parsedETags, out ErrorResponse))
                    {
                        ErrorResponse ??= $"Invalid redacted commit '{expectedId}'!";
                        return false;
                    }

                    if (cObj["roamingNetworkId"]?.Type != JTokenType.String || cObj["roamingNetworkId"]!.Value<String>() != rnId)
                    {
                        ErrorResponse = "Redacted commit roamingNetworkId mismatch!";
                        return false;
                    }

                    if ((UInt64) revVal.Value<Int64>() != prevRevision + 1)
                    {
                        ErrorResponse = $"Redacted commit '{cid}' revision mismatch!";
                        return false;
                    }

                    if (cObj["parentIds"] is not JArray parentIdsArr ||
                        !parentIdsArr.Any(parentId => parentId.Type == JTokenType.String && parentId.Value<String>() == prevCommitId))
                    {
                        ErrorResponse = $"Redacted commit '{cid}' parentIds do not reference previous commit!";
                        return false;
                    }

                    redactedCommitIds.Add(cid);
                    commitLeavesById[cid] = (cid, parsedETags, (UInt64) revVal.Value<Int64>());
                    prevCommitId = cid;
                    prevRevision = (UInt64) revVal.Value<Int64>();
                }
                else
                {
                    if (!RoamingNetworkCommit.TryParse(cObj, out var parsedCommit, out ErrorResponse))
                        return false;

                    if (parsedCommit.Id.ToString() != expectedId)
                    {
                        ErrorResponse = $"Archive segment commit {i} id '{parsedCommit.Id}' does not match info.commitIds[{i}] '{expectedId}'!";
                        return false;
                    }

                    if (parsedCommit.RoamingNetworkId.ToString() != rnId            ||
                        parsedCommit.Revision                    != prevRevision + 1 ||
                        !parsedCommit.ParentIds.Any(parentId => parentId.ToString() == prevCommitId))
                    {
                        ErrorResponse = $"Unredacted commit '{parsedCommit.Id}' violates segment chain invariants!";
                        return false;
                    }

                    commitLeavesById[expectedId] = (expectedId, parsedCommit.ETags, parsedCommit.Revision);
                    prevCommitId = expectedId;
                    prevRevision = parsedCommit.Revision;
                }
            }

            if (info.CommitIds[^1] != info.EndId)
            {
                ErrorResponse = "Archive segment last commitId must equal info.endId!";
                return false;
            }

            if (prevRevision != info.ToRevision)
            {
                ErrorResponse = "Archive segment does not terminate at info.endId / info.toRevision!";
                return false;
            }

            // Redacted commits require checkpoint Merkle verification so their {commitId, eTags, revision} cannot be forged!
            var checkpointsList = Checkpoints ?? [];
            var verifiedCpIds   = ImmutableArray.CreateBuilder<String>();
            var provenCommits   = new HashSet<String>(StringComparer.Ordinal);

            String prevBoundaryId = info.RootId.ToString();
            var    firstCheckpoint = true;
            foreach (var cp in checkpointsList.OrderBy(c => c.Sequence))
            {
                var cpCommitId = cp.CommitId.ToString();
                var hasHead    = commitLeavesById.TryGetValue(cpCommitId, out var head);
                var isFirst    = firstCheckpoint;
                firstCheckpoint = false;

                if (Authenticated)
                {

                    if (!hasHead                                                               ||
                        cp.RoamingNetworkId.ToString() != baseCommit.RoamingNetworkId.ToString() ||
                        cp.Epoch                       != baseCommit.Epoch                       ||
                        cp.Revision                    != head.Revision                          ||
                        !cp.ETags.SequenceEqual(head.ETags))
                    {
                        ErrorResponse = "Authenticated checkpoint head does not match the archive segment!";
                        return false;
                    }

                    // The signed head authenticates this base directly: its earlier Merkle tree is not rebuilt.
                    if (isFirst && cpCommitId == info.RootId.ToString() && info.FromRevision > 0)
                    {
                        provenCommits.Add(cpCommitId);
                        continue;
                    }

                }

                if (!hasHead)
                    continue;

                // Collect canonical commits of this checkpoint:
                // - Sequence 0 starting from genesis (fromRevision == 0) includes base.commit (genesis) at index 0!
                // - A final checkpoint repeating the previous checkpoint's commit holds that commit alone (11.2).
                var slice = new List<(String CommitId, ImmutableArray<ETag> ETags, UInt64 Revision)>();
                if (cpCommitId == info.RootId.ToString() || (cp.IsFinal && cpCommitId == prevBoundaryId))
                {
                    slice.Add(commitLeavesById[cpCommitId]);
                }
                else
                {
                    if (cp.Sequence == 0 && info.FromRevision == 0 && prevBoundaryId == info.RootId.ToString())
                        slice.Add(commitLeavesById[info.RootId.ToString()]);

                    var collecting = prevBoundaryId == info.RootId.ToString();
                    foreach (var cid in info.CommitIds.Select(id => id.ToString()))
                    {
                        if (!collecting)
                        {
                            if (cid == prevBoundaryId)
                                collecting = true;
                            continue;
                        }
                        slice.Add(commitLeavesById[cid]);
                        if (cid == cpCommitId)
                            break;
                    }
                }

                if ((UInt64) slice.Count != cp.CommitsSize)
                {
                    ErrorResponse = $"Checkpoint '{cp.Id}' commits size {cp.CommitsSize} does not match segment slice size {slice.Count}!";
                    return false;
                }

                var leafHashes = slice.Select(l => {
                    var leafJson = new JObject(
                        new JProperty("commitId", l.CommitId),
                        new JProperty("eTags",    new JArray(l.ETags.Select(e => e.ToJSON()))),
                        new JProperty("revision", l.Revision)
                    );
                    return POIMerkleTree.LeafHash(cp.IdentificationHash, CanonicalJSON.ToUTF8Bytes(leafJson));
                }).ToArray();

                var computedRoot = Convert.ToHexStringLower(POIMerkleTree.RootOfLeafHashes(cp.IdentificationHash, leafHashes));
                if (computedRoot != cp.CommitsRoot)
                {
                    ErrorResponse = $"Checkpoint '{cp.Id}' commits Merkle root does not match archive segment commits!";
                    return false;
                }

                foreach (var l in slice)
                    provenCommits.Add(l.CommitId);

                verifiedCpIds.Add(cp.Id.ToString());
                prevBoundaryId = cpCommitId;
            }

            if (redactedCommitIds.Count > 0 && redactedCommitIds.Any(id => !provenCommits.Contains(id)))
            {
                ErrorResponse = "Every redacted commit in an archive segment must be proven by a checkpoint commits Merkle tree!";
                return false;
            }

            var cpMap = checkpointsList.ToDictionary(c => c.Id.ToString(), StringComparer.Ordinal);

            var missingPrice  = new List<String>();
            var missingStatus = new List<String>();

            // Verify optional checkpointPriceStatements
            var priceCpCount = 0;
            if (SegmentJSON["checkpointPriceStatements"] is JToken cpsToken)
            {
                if (cpsToken is not JArray cpsArr || cpsArr.Count == 0)
                {
                    ErrorResponse = "checkpointPriceStatements must be a non-empty array when present!";
                    return false;
                }

                foreach (var entry in cpsArr.OfType<JObject>())
                {
                    var cpId = entry["checkpointId"]?.Value<String>() ?? "";
                    if (entry["priceStatements"] is not JArray psArr || psArr.Count == 0)
                    {
                        ErrorResponse = $"Invalid priceStatements entry for checkpoint '{cpId}'!";
                        return false;
                    }

                    var parsedPs = new List<RoamingNetworkPriceStatement>(psArr.Count);
                    foreach (var item in psArr.OfType<JObject>())
                    {
                        if (!RoamingNetworkPriceStatement.TryParse(item, out var ps, out ErrorResponse))
                            return false;
                        parsedPs.Add(ps);
                    }

                    if (cpMap.TryGetValue(cpId, out var cp))
                    {
                        var ordered = RoamingNetworkPriceStatement.InOrder(parsedPs);
                        if ((UInt64) ordered.Count != cp.PriceStatementsSize ||
                            RoamingNetworkPriceStatement.RootOf(ordered, cp.IdentificationHash) != cp.PriceStatementsRoot)
                        {
                            ErrorResponse = $"Archived priceStatements root mismatch for checkpoint '{cpId}'!";
                            return false;
                        }
                    }
                    else
                        missingPrice.Add(cpId);

                    priceCpCount++;
                }
            }

            // Verify optional checkpointStatusStatements
            var statusCpCount = 0;
            if (SegmentJSON["checkpointStatusStatements"] is JToken cssToken)
            {
                if (cssToken is not JArray cssArr || cssArr.Count == 0)
                {
                    ErrorResponse = "checkpointStatusStatements must be a non-empty array when present!";
                    return false;
                }

                foreach (var entry in cssArr.OfType<JObject>())
                {
                    var cpId = entry["checkpointId"]?.Value<String>() ?? "";
                    if (entry["statusStatements"] is not JArray ssArr || ssArr.Count == 0)
                    {
                        ErrorResponse = $"Invalid statusStatements entry for checkpoint '{cpId}'!";
                        return false;
                    }

                    var parsedSs = new List<RoamingNetworkStatusStatement>(ssArr.Count);
                    foreach (var item in ssArr.OfType<JObject>())
                    {
                        if (!RoamingNetworkStatusStatement.TryParse(item, out var ss, out ErrorResponse))
                            return false;
                        parsedSs.Add(ss);
                    }

                    if (cpMap.TryGetValue(cpId, out var cp))
                    {
                        var ordered = RoamingNetworkStatusStatement.InOrder(parsedSs);
                        if ((UInt64) ordered.Count != cp.StatusStatementsSize ||
                            RoamingNetworkStatusStatement.RootOf(ordered, cp.IdentificationHash) != cp.StatusStatementsRoot)
                        {
                            ErrorResponse = $"Archived statusStatements root mismatch for checkpoint '{cpId}'!";
                            return false;
                        }
                    }
                    else
                        missingStatus.Add(cpId);

                    statusCpCount++;
                }
            }

            Verified = new VerifiedArchiveSegment(
                info.Number,
                info.RootId.ToString(),
                info.EndId.ToString(),
                info.FromRevision,
                info.ToRevision,
                hasPrunedRn,
                commitsArr.Count,
                redactedCommitIds.ToImmutable(),
                verifiedCpIds.ToImmutable(),
                priceCpCount,
                statusCpCount
            );

            ArchiveVerificationCoverage coverageOf(Int32 Supplied, List<String> Missing)
                => new (Supplied,
                        Supplied,
                        Supplied - Missing.Count,
                        Authenticated ? Supplied - Missing.Count : 0,
                        [.. Missing.Distinct(StringComparer.Ordinal)]);

            Coverage = new ArchiveSegmentCoverage(
                coverageOf(priceCpCount,  missingPrice),
                coverageOf(statusCpCount, missingStatus),
                [.. new[] { info.RootId.ToString() }.Concat(info.CommitIds.Select(id => id.ToString())).
                                                     Distinct(StringComparer.Ordinal).
                                                     Where(id => !provenCommits.Contains(id))]
            );

            ErrorResponse = null;
            return true;

        }


        #region Private Helpers

        private static readonly Dictionary<String, String> ChildArrayToEntityType = new (StringComparer.Ordinal) {
            [RoamingNetwork.PropertyKeys.ChargingStationOperators]     = nameof(ChargingStationOperator),
            [ChargingStationOperator.PropertyKeys.ChargingPools]       = nameof(ChargingPool),
            [ChargingPool.PropertyKeys.ChargingStations]               = nameof(ChargingStation),
            [ChargingStation.PropertyKeys.EVSEs]                       = nameof(EVSE),
            [RoamingNetwork.PropertyKeys.EMobilityProviders]           = nameof(EMobilityProvider),
            [RoamingNetwork.PropertyKeys.GridOperators]                = nameof(GridOperator),
            [RoamingNetwork.PropertyKeys.ParkingOperators]             = nameof(ParkingOperator),
            [ParkingOperator.PropertyKeys.ParkingSpaces]               = nameof(ParkingSpace),
            [ChargingStationOperator.PropertyKeys.ParkingSpaces]       = nameof(ParkingSpace),
            [GridOperator.PropertyKeys.GridConnectionPoints]           = nameof(GridConnectionPoint),
        };

        private static JObject PruneTargetsFromNode(JObject                                FullEntity,
                                                    POITreeNode                            Node,
                                                    String                                 CurrentKind,
                                                    ETagHashAlgorithm                      HashAlgorithm,
                                                    HashSet<(String Type, String Id)>      TargetSet,
                                                    out Boolean                            AnyRemoved)
        {
            AnyRemoved = false;
            var result = (JObject) Node.Skeleton.DeepClone();

            foreach (var childArray in POIEffectiveTree.ChildArraysOf(CurrentKind))
            {
                if (!FullEntity.TryGetValue(childArray, out var rawVal) || rawVal is not JArray fullArr || fullArr.Count == 0)
                    continue;

                var treeArray   = Node.Arrays[childArray];
                var entityType  = ChildArrayToEntityType.GetValueOrDefault(childArray, childArray);
                var keptLeaves  = new List<(Int32 Index, JObject Entity)>(fullArr.Count);
                var arrayChanged = false;

                for (var idx = 0; idx < fullArr.Count; idx++)
                {
                    var childObj = (JObject) fullArr[idx];
                    var childId  = childObj["@id"]?.Value<String>() ?? "";

                    if (TargetSet.Contains((entityType, childId)) || TargetSet.Any(t => t.Id == childId))
                    {
                        arrayChanged = true;
                        AnyRemoved   = true;
                        continue;
                    }

                    if (treeArray.Children is not null && idx < treeArray.Children.Count)
                    {
                        var subPruned = PruneTargetsFromNode(childObj, treeArray.Children[idx], childArray, HashAlgorithm, TargetSet, out var subRemoved);
                        if (subRemoved)
                        {
                            arrayChanged = true;
                            AnyRemoved   = true;
                            keptLeaves.Add((idx, subPruned));
                        }
                        else
                        {
                            keptLeaves.Add((idx, (JObject) childObj.DeepClone()));
                        }
                    }
                    else
                    {
                        keptLeaves.Add((idx, (JObject) childObj.DeepClone()));
                    }
                }

                if (!arrayChanged)
                {
                    result[childArray] = new JArray(keptLeaves.Select(l => l.Entity));
                }
                else if (keptLeaves.Count == 0)
                {
                    // Every child in this array was erased -> keep pruned { @merkleRoot, @size } already on Node.Skeleton!
                }
                else
                {
                    result[childArray] = new JObject(
                        new JProperty(POIEffectiveTree.SizeProperty,   (UInt64) treeArray.LeafHashes.Count),
                        new JProperty(POIEffectiveTree.LeavesProperty, new JArray(
                            keptLeaves.Select(l => new JObject(
                                new JProperty(POIEffectiveTree.IndexProperty,     l.Index),
                                new JProperty(POIEffectiveTree.AuditPathProperty, new JArray(
                                    POIMerkleTree.AuditPathOfLeafHashes(HashAlgorithm, treeArray.LeafHashes, l.Index).
                                                  Select(h => Convert.ToHexStringLower(h))
                                )),
                                new JProperty(POIEffectiveTree.EntityProperty,    l.Entity)
                            ))
                        ))
                    );
                }
            }

            return result;
        }

        private static Boolean ContainsAnyEntityId(JToken? Token, HashSet<String> TargetIds)
        {
            if (Token is JObject obj)
            {
                if (obj["@id"]?.Type == JTokenType.String && TargetIds.Contains(obj["@id"]!.Value<String>()!))
                    return true;
                foreach (var prop in obj.Properties())
                    if (ContainsAnyEntityId(prop.Value, TargetIds))
                        return true;
            }
            else if (Token is JArray arr)
            {
                foreach (var item in arr)
                    if (ContainsAnyEntityId(item, TargetIds))
                        return true;
            }
            return false;
        }

        private static Boolean ContainsEntityId(JToken? Token, String TargetId)
        {
            if (Token is JObject obj)
            {
                if (obj["@id"]?.Type == JTokenType.String && obj["@id"]!.Value<String>() == TargetId)
                    return true;
                foreach (var prop in obj.Properties())
                    if (ContainsEntityId(prop.Value, TargetId))
                        return true;
            }
            else if (Token is JArray arr)
            {
                foreach (var item in arr)
                    if (ContainsEntityId(item, TargetId))
                        return true;
            }
            return false;
        }

        private static Boolean ValidateRedactedMeta(JObject                          RedObj,
                                                    [NotNullWhen(false)] out String? ErrorResponse)
        {
            if (!HistoricalMeterEvidence.Only(RedObj, "A commit redaction marker", out ErrorResponse,
                                              "erasedAt", "entities", "reason"))
            {
                return false;
            }

            if (RedObj["erasedAt"]?.Type != JTokenType.String ||
                RedObj["erasedAt"]!.Value<String>() is not String ts ||
                !DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedTs) ||
                parsedTs.ToISO8601() != ts)
            {
                ErrorResponse = "Redaction erasedAt must be an ISO-8601 millisecond UTC timestamp!";
                return false;
            }

            if (RedObj["entities"] is not JArray entArr || entArr.Count == 0)
            {
                ErrorResponse = "Redaction entities must be a non-empty array!";
                return false;
            }

            foreach (var ent in entArr)
            {
                if (ent is not JObject entObj ||
                    !HistoricalMeterEvidence.Only(entObj, "A redacted entity reference", out ErrorResponse, "entityType", "entityId") ||
                    String.IsNullOrWhiteSpace(entObj["entityType"]?.Value<String>()) ||
                    String.IsNullOrWhiteSpace(entObj["entityId"]?.Value<String>()))
                {
                    ErrorResponse ??= "Invalid redacted entity reference!";
                    return false;
                }
            }

            if (RedObj["reason"] is JToken rTok && (rTok.Type != JTokenType.String || String.IsNullOrWhiteSpace(rTok.Value<String>())))
            {
                ErrorResponse = "Redaction reason must be a non-empty string when present!";
                return false;
            }

            ErrorResponse = null;
            return true;
        }

        private static Boolean TryParseETagList(JArray                           Arr,
                                                out ImmutableArray<ETag>         ETags,
                                                [NotNullWhen(false)] out String? ErrorResponse)
        {
            ETags = [];
            if (Arr.Count == 0)
            {
                ErrorResponse = "Commit eTags must be non-empty!";
                return false;
            }

            var builder = ImmutableArray.CreateBuilder<ETag>(Arr.Count);
            foreach (var item in Arr)
            {
                if (!CheckpointEvidenceRecord.TryParseHexETag(item, out var etag, out ErrorResponse))
                    return false;
                builder.Add(etag);
            }

            ETags         = builder.MoveToImmutable();
            ErrorResponse = null;
            return true;
        }

        #endregion

    }

}

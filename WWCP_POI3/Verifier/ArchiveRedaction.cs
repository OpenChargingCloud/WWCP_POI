/*
 * Copyright (c) 2014-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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
        /// <c>effectiveTree</c> ETag in <c>base.commit.eTags</c>) when any target appears in <c>base</c>, prunes a
        /// <c>base.prunedRoamingNetwork</c> of an earlier redaction further, and replaces
        /// <c>changeSet</c>/<c>signatures</c> on commits touching a target with a <c>redacted</c> stub while preserving
        /// <c>@id</c>, <c>revision</c>, <c>eTags</c> and <c>parentIds</c> for checkpoint Merkle verification (10.4), and
        /// each archived price or status statement of a target with its <c>digest</c> and a <c>redacted</c> marker.
        /// </summary>
        /// <remarks>
        /// Erasing an entity erases all below it: a commit is redacted where it touches a target or what is below one, at any
        /// depth, in the version before the commit or in the one after it, whether its change names the parent or not. The
        /// marker names the target. The roaming network and its operator are no targets: the root of the base is of them.
        /// </remarks>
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

                // What they say is part of the root of every version: without it nothing of the base can be verified any more.
                if (t.EntityType is nameof(RoamingNetwork) or nameof(RoamingNetworkOperator))
                {
                    ErrorResponse = $"The {t.EntityType} '{t.EntityId}' can not be erased from an archive segment, as its base is verified with it!";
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

            // What nobody reads there might name what is erased.
            if (!NamesOnlyWhatABaseHolds(baseObj, out ErrorResponse))
                return false;

            var targetKeys = Targets.Select(t => RoamingNetwork.MergeKey.Of(t.EntityType, t.EntityId)).ToHashSet();
            var targetIds  = Targets.Select(t => t.EntityId).ToHashSet(StringComparer.Ordinal);
            var places     = new ArchivePlaces(baseObj["roamingNetwork"] as JObject ?? baseObj["prunedRoamingNetwork"] as JObject);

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

                if (!TryPrune(parsedRn.ToEffectiveContentJSON(), POIEffectiveTree.RoamingNetworkKind, nameof(RoamingNetwork), effTreeTag.HashAlgorithm, targetKeys, targetIds, out var prunedRoot, out ErrorResponse))
                    return false;

                if (prunedRoot is not null)
                {
                    baseObj.Remove("roamingNetwork");
                    baseObj["hashAlgorithm"]        = effTreeTag.HashAlgorithm.ToText();
                    baseObj["prunedRoamingNetwork"] = prunedRoot;
                }
            }

            // Pruned by an earlier redaction: pruned further, its root still the effectiveTree of its commit.
            else if (baseObj["prunedRoamingNetwork"] is JObject prunedJson)
            {

                if (!TryGetHashAlgorithm(baseObj, rootCommit, out var hashAlgorithm, out ErrorResponse))
                    return false;

                if (!POIEffectiveTree.TryDigest((JObject) prunedJson.DeepClone(), POIEffectiveTree.RoamingNetworkKind, hashAlgorithm, out _, out ErrorResponse) ||
                    !TryPrune(prunedJson, POIEffectiveTree.RoamingNetworkKind, nameof(RoamingNetwork), hashAlgorithm, targetKeys, targetIds, out var prunedFurther, out ErrorResponse))
                {
                    return false;
                }

                if (prunedFurther is not null)
                    baseObj["prunedRoamingNetwork"] = prunedFurther;

            }

            // What the base remembers of the last changes of what is erased goes with it.
            if (baseObj[RoamingNetworkHistory.PropertyKeys.EffectiveLastChanges] is JArray lastChanges)
            {

                foreach (var lastChange in lastChanges.OfType<JObject>().ToArray())
                    if (TextOf(lastChange, "entityType") is String entityType &&
                        TextOf(lastChange, "entityId")   is String entityId   &&
                        Targets.Any(t => places.WasAtOrBelow(entityType, entityId, t.EntityType, t.EntityId)))
                    {
                        lastChange.Remove();
                    }

                if (lastChanges.Count == 0)
                    baseObj.Remove(RoamingNetworkHistory.PropertyKeys.EffectiveLastChanges);

            }

            // 2. Redact commits whose changeSet touches any target, or what is below one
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

                var matchedTargets = new HashSet<ArchiveRedactionTarget>();

                foreach (var ch in changesArr.OfType<JObject>())
                {

                    var changedPlaces = places.Apply(ch);
                    var eType         = TextOf(ch, "entityType");
                    var eId           = TextOf(ch, "entityId");

                    // Also inspect embedded added/removed JSON payloads for any target @id!
                    foreach (var t in Targets)
                        if ((eType == t.EntityType && eId == t.EntityId)                                       ||
                             changedPlaces.Any(place => ArchivePlaces.IsAtOrBelow(place, t.EntityType, t.EntityId)) ||
                             ContainsEntityId(ch["newValue"], t.EntityId)                                      ||
                             ContainsEntityId(ch["oldValue"], t.EntityId))
                        {
                            matchedTargets.Add(t);
                        }

                }

                if (matchedTargets.Count > 0)
                {
                    commitObj.Remove("changeSet");
                    commitObj.Remove("signatures");
                    commitObj["redacted"] = MarkerOf(matchedTargets, erasedIso, Reason);
                }
            }

            // 3. Erase the archived statements of any target, and of what was below one in a version of the segment
            foreach (var kind in ArchivedStatementKind.All)
            {

                if (clone[kind.Batches] is not JToken batchesToken)
                    continue;

                if (batchesToken is not JArray batchesArr)
                {
                    ErrorResponse = $"{kind.Batches} must be a non-empty array when present!";
                    return false;
                }

                foreach (var batchToken in batchesArr)
                {

                    if (!TryReadBatch(batchToken, kind, out _, out var statements, out ErrorResponse))
                        return false;

                    var erasedAny = false;

                    for (var i = 0; i < statements.Count; i++)
                    {

                        if (statements[i].IsErased)
                            continue;

                        var matchedTargets = Targets.Where(t => places.WasAtOrBelow(statements[i].EntityType!, statements[i].EntityId!, t.EntityType, t.EntityId)).ToHashSet();

                        if (matchedTargets.Count > 0)
                        {
                            erasedAny     = true;
                            statements[i] = new ArchivedStatement(
                                                statements[i].Digest,
                                                new JObject(
                                                    new JProperty("digest",    statements[i].Digest),
                                                    new JProperty("redacted",  MarkerOf(matchedTargets, erasedIso, Reason))
                                                )
                                            );
                        }

                    }

                    // The order of an erased statement can no longer be calculated: the batch is given in the one of the tree.
                    if (erasedAny)
                        batchToken[kind.Statements] = new JArray(statements.Select(statement => statement.JSON));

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

            if (SegmentJSON["base"] is JObject givenBase && !NamesOnlyWhatABaseHolds(givenBase, out ErrorResponse))
                return false;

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
                if (!TryGetHashAlgorithm(baseObj, baseCommit, out var hashAlg, out ErrorResponse))
                    return false;

                if (baseObj["prunedRoamingNetwork"] is not JObject prunedObj ||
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
                    (cObj.TryGetValue("epoch", out var epochToken) ? IntegerOf(epochToken) : 1) != baseCommit.Epoch)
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
                        !ValidateRedactedMeta(redObj, "A commit redaction marker", out ErrorResponse))
                    {
                        return false;
                    }

                    if (cObj["@context"] is JToken commitContext &&
                       (commitContext.Type != JTokenType.String || commitContext.Value<String>() != RoamingNetworkCommit.JSONLDContext))
                    {
                        ErrorResponse = "Invalid @context on redacted archived commit!";
                        return false;
                    }

                    var cid = TextOf(cObj, "@id");
                    if (cid != expectedId ||
                        IntegerOf(cObj["revision"]) is not Decimal revision || revision < 1 ||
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

                    if (revision != (Decimal) prevRevision + 1)
                    {
                        ErrorResponse = $"Redacted commit '{cid}' revision mismatch!";
                        return false;
                    }

                    if (cObj["parentIds"] is JArray givenParentIds && givenParentIds.Any(parentId => parentId.Type != JTokenType.String))
                    {
                        ErrorResponse = $"The parentIds of redacted commit '{cid}' must be texts!";
                        return false;
                    }

                    if (cObj["parentIds"] is not JArray parentIdsArr ||
                        !parentIdsArr.Any(parentId => parentId.Value<String>() == prevCommitId))
                    {
                        ErrorResponse = $"Redacted commit '{cid}' parentIds do not reference previous commit!";
                        return false;
                    }

                    redactedCommitIds.Add(cid);
                    commitLeavesById[cid] = (cid, parsedETags, (UInt64) revision);
                    prevCommitId = cid;
                    prevRevision = (UInt64) revision;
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

            // A checkpoint given twice is a mistake of whoever collected them: refused, as beside a trusted archive.
            if (checkpointsList.GroupBy(c => c.Id).FirstOrDefault(given => given.Count() > 1) is IGrouping<RoamingNetworkCheckpoint_Id, RoamingNetworkCheckpoint> twice)
            {
                ErrorResponse = $"The checkpoint '{twice.Key}' is given more than once!";
                return false;
            }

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

            // Verify optional checkpointPriceStatements and checkpointStatusStatements
            if (!TryCheckBatches(SegmentJSON, ArchivedStatementKind.Price,  cpMap, out var priceCpCount,  out var missingPrice,  out ErrorResponse) ||
                !TryCheckBatches(SegmentJSON, ArchivedStatementKind.Status, cpMap, out var statusCpCount, out var missingStatus, out ErrorResponse))
            {
                return false;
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

        #region (class) ArchivedStatementKind

        /// <summary>
        /// The price or the status statements of an archive segment: how it names them, and how a checkpoint proves them.
        /// </summary>
        private sealed record ArchivedStatementKind(String                                   Batches,
                                                    String                                   Statements,
                                                    String                                   Description,
                                                    ArchivedStatementKind.TryParseStatement  TryParse,
                                                    Func<RoamingNetworkCheckpoint, UInt64>   SizeOf,
                                                    Func<RoamingNetworkCheckpoint, String?>  RootOf)
        {

            internal delegate Boolean TryParseStatement(JObject                           JSON,
                                                        out ArchivedStatement             Statement,
                                                        [NotNullWhen(false)] out String?  ErrorResponse);

            internal static readonly ArchivedStatementKind Price   = new (RoamingNetworkArchiveSegment.PropertyKeys.CheckpointPriceStatements,
                                                                          "priceStatements",
                                                                          "price statement",
                                                                          TryParsePriceStatement,
                                                                          checkpoint => checkpoint.PriceStatementsSize,
                                                                          checkpoint => checkpoint.PriceStatementsRoot);

            internal static readonly ArchivedStatementKind Status  = new (RoamingNetworkArchiveSegment.PropertyKeys.CheckpointStatusStatements,
                                                                          "statusStatements",
                                                                          "status statement",
                                                                          TryParseStatusStatement,
                                                                          checkpoint => checkpoint.StatusStatementsSize,
                                                                          checkpoint => checkpoint.StatusStatementsRoot);

            internal static readonly ArchivedStatementKind[] All   = [ Price, Status ];

            private static Boolean TryParsePriceStatement(JObject                           JSON,
                                                          out ArchivedStatement             Statement,
                                                          [NotNullWhen(false)] out String?  ErrorResponse)
            {

                var parsed = RoamingNetworkPriceStatement.TryParse(JSON, out var statement, out ErrorResponse);

                Statement = parsed
                                ? new ArchivedStatement(statement!.Digest, JSON, statement.EntityType, statement.EntityId, statement.Sequence)
                                : default;

                return parsed;

            }

            private static Boolean TryParseStatusStatement(JObject                           JSON,
                                                           out ArchivedStatement             Statement,
                                                           [NotNullWhen(false)] out String?  ErrorResponse)
            {

                var parsed = RoamingNetworkStatusStatement.TryParse(JSON, out var statement, out ErrorResponse);

                Statement = parsed
                                ? new ArchivedStatement(statement!.Digest, JSON, statement.EntityType, statement.EntityId, statement.Sequence)
                                : default;

                return parsed;

            }

        }

        /// <summary>
        /// A statement of a batch, or what is left of an erased one: its digest.
        /// </summary>
        private readonly record struct ArchivedStatement(String   Digest,
                                                         JObject  JSON,
                                                         String?  EntityType   = null,
                                                         String?  EntityId     = null,
                                                         UInt64   Sequence     = 0)
        {

            internal Boolean IsErased
                => EntityType is null;

            /// <summary>
            /// The order of the leaves of a checkpoint (12.3, 12.6).
            /// </summary>
            internal static Int32 Compare(ArchivedStatement  Left,
                                          ArchivedStatement  Right)
            {

                var order = String.CompareOrdinal(Left.EntityType, Right.EntityType);

                if (order == 0)
                    order = String.CompareOrdinal(Left.EntityId, Right.EntityId);

                if (order == 0)
                    order = Left.Sequence.CompareTo(Right.Sequence);

                return order != 0
                           ? order
                           : String.CompareOrdinal(Left.Digest, Right.Digest);

            }

        }

        #endregion

        #region (private static) TryReadBatch   (Entry, Kind, out CheckpointId, out Statements, out ErrorResponse)

        /// <summary>
        /// Read the statements a checkpoint proves, in the order of its tree. That of an erased one can not be calculated: a
        /// batch holding one is given in this order, which the others are checked for, and names each statement once.
        /// </summary>
        private static Boolean TryReadBatch(JToken                            Entry,
                                            ArchivedStatementKind             Kind,
                                            out String                        CheckpointId,
                                            out List<ArchivedStatement>       Statements,
                                            [NotNullWhen(false)] out String?  ErrorResponse)
        {

            CheckpointId  = "";
            Statements    = [];

            if (Entry is not JObject entry)
            {
                ErrorResponse = $"An archived {Kind.Statements} entry must be a JSON object!";
                return false;
            }

            if (!HistoricalMeterEvidence.Only(entry, $"An archived {Kind.Statements} entry", out ErrorResponse, "checkpointId", Kind.Statements))
                return false;

            if (TextOf(entry, "checkpointId") is not String checkpointId)
            {
                ErrorResponse = "The property 'checkpointId' must be a text!";
                return false;
            }

            CheckpointId = checkpointId;

            if (entry[Kind.Statements] is not JArray statementsArr || statementsArr.Count == 0)
            {
                ErrorResponse = $"Invalid {Kind.Statements} entry for checkpoint '{checkpointId}'!";
                return false;
            }

            foreach (var item in statementsArr)
            {

                if (item is not JObject json)
                {
                    ErrorResponse = $"An archived {Kind.Description} must be a JSON object!";
                    return false;
                }

                if (json.TryGetValue("redacted", out var redacted))
                {

                    if (!HistoricalMeterEvidence.Only(json, $"An erased {Kind.Description}", out ErrorResponse, "digest", "redacted"))
                        return false;

                    if (TextOf(json, "digest") is not String digest || digest.Length != 64 || !digest.All(Char.IsAsciiHexDigitLower))
                    {
                        ErrorResponse = $"The digest of an erased {Kind.Description} must be 64 lowercase hexadecimal digits!";
                        return false;
                    }

                    if (redacted is not JObject marker)
                    {
                        ErrorResponse = $"The redaction marker of an erased {Kind.Description} must be a JSON object!";
                        return false;
                    }

                    if (!ValidateRedactedMeta(marker, "A statement redaction marker", out ErrorResponse))
                        return false;

                    Statements.Add(new ArchivedStatement(digest, json));

                }

                else if (Kind.TryParse(json, out var statement, out ErrorResponse))
                    Statements.Add(statement);

                else
                    return false;

            }

            if (!Statements.Any(statement => statement.IsErased))
            {

                Statements     = [ .. Statements.DistinctBy(statement => statement.Digest).
                                                 Order     (Comparer<ArchivedStatement>.Create(ArchivedStatement.Compare)) ];

                ErrorResponse  = null;
                return true;

            }

            if (Statements.DistinctBy(statement => statement.Digest).Count() != Statements.Count)
            {
                ErrorResponse = $"The archived {Kind.Statements} for checkpoint '{checkpointId}' name a statement twice!";
                return false;
            }

            var others = Statements.Where(statement => !statement.IsErased).ToArray();

            for (var i = 1; i < others.Length; i++)
                if (ArchivedStatement.Compare(others[i - 1], others[i]) > 0)
                {
                    ErrorResponse = $"The archived {Kind.Statements} for checkpoint '{checkpointId}' are not in the order of its tree!";
                    return false;
                }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) TryCheckBatches(SegmentJSON, Kind, Checkpoints, out Count, out Missing, out ErrorResponse)

        /// <summary>
        /// Check the archived statements of the given kind, each batch against the root of its checkpoint, where it is given.
        /// </summary>
        private static Boolean TryCheckBatches(JObject                                       SegmentJSON,
                                               ArchivedStatementKind                         Kind,
                                               Dictionary<String, RoamingNetworkCheckpoint>  Checkpoints,
                                               out Int32                                     Count,
                                               out List<String>                              Missing,
                                               [NotNullWhen(false)] out String?              ErrorResponse)
        {

            Count          = 0;
            Missing        = [];
            ErrorResponse  = null;

            if (SegmentJSON[Kind.Batches] is not JToken batchesToken)
                return true;

            if (batchesToken is not JArray batchesArr || batchesArr.Count == 0)
            {
                ErrorResponse = $"{Kind.Batches} must be a non-empty array when present!";
                return false;
            }

            foreach (var entry in batchesArr)
            {

                if (!TryReadBatch(entry, Kind, out var checkpointId, out var statements, out ErrorResponse))
                    return false;

                if (Checkpoints.TryGetValue(checkpointId, out var checkpoint))
                {

                    var root = Convert.ToHexStringLower(
                                   POIMerkleTree.RootOfLeafHashes(
                                       checkpoint.IdentificationHash,
                                       [ .. statements.Select(statement => POIMerkleTree.LeafHash(checkpoint.IdentificationHash, Convert.FromHexString(statement.Digest))) ]
                                   )
                               );

                    if ((UInt64) statements.Count != Kind.SizeOf(checkpoint) || root != Kind.RootOf(checkpoint))
                    {
                        ErrorResponse = $"Archived {Kind.Statements} root mismatch for checkpoint '{checkpointId}'!";
                        return false;
                    }

                }

                // Nothing but the root of the checkpoint tells the digest of an erased statement from an invented one.
                else if (statements.Any(statement => statement.IsErased))
                {
                    ErrorResponse = $"Every erased {Kind.Description} in an archive segment must be proven by the root of its checkpoint!";
                    return false;
                }

                else
                    Missing.Add(checkpointId);

                Count++;

            }

            return true;

        }

        #endregion

        #region (private static) MarkerOf(Targets, ErasedAt, Reason) / TextOf(JSON, Property) / IntegerOf(JSON)

        /// <summary>
        /// The marker of what is erased: when, for which of the targets, and why.
        /// </summary>
        private static JObject MarkerOf(IEnumerable<ArchiveRedactionTarget>  Targets,
                                        String                               ErasedAt,
                                        String?                              Reason)
        {

            var marker = new JObject(
                             new JProperty("erasedAt", ErasedAt),
                             new JProperty("entities", new JArray(Targets.OrderBy(t => t.EntityType, StringComparer.Ordinal).
                                                                          ThenBy (t => t.EntityId,   StringComparer.Ordinal).
                                                                          Select (t => new JObject(
                                                                                           new JProperty("entityType", t.EntityType),
                                                                                           new JProperty("entityId",   t.EntityId)
                                                                                       ))))
                         );

            if (!String.IsNullOrWhiteSpace(Reason))
                marker["reason"] = Reason.Trim();

            return marker;

        }

        private static String? TextOf(JObject  JSON,
                                      String   Property)

            => JSON[Property] is JValue { Type: JTokenType.String } text
                   ? text.Value<String>()
                   : null;

        private static Decimal? IntegerOf(JToken? JSON)

            => JSON is JValue { Type: JTokenType.Integer } integer
                   ? POIEffectiveTree.IntegerOf(integer)
                   : null;

        #endregion

        #region (private static) NamesOnlyWhatABaseHolds(Base, out ErrorResponse) / TryGetHashAlgorithm(Base, Commit, ...)

        /// <summary>
        /// Whether the given base of a segment names nothing but the properties of a snapshot, complete or pruned: what else it
        /// names, nobody reads, and no redaction finds what is to be erased in it.
        /// </summary>
        private static Boolean NamesOnlyWhatABaseHolds(JObject                           Base,
                                                       [NotNullWhen(false)] out String?  ErrorResponse)

            => HistoricalMeterEvidence.Only(Base, "An archive segment base", out ErrorResponse,
                                            "@context",
                                            RoamingNetworkHistory.PropertyKeys.Timestamp,
                                            RoamingNetworkHistory.PropertyKeys.Commit,
                                            RoamingNetworkHistory.PropertyKeys.RoamingNetwork,
                                            "prunedRoamingNetwork",
                                            "hashAlgorithm",
                                            RoamingNetworkHistory.PropertyKeys.EffectiveLastChanges,
                                            RoamingNetworkHistory.PropertyKeys.RuntimeStatus,
                                            RoamingNetworkHistory.PropertyKeys.Epoch,
                                            RoamingNetworkHistory.PropertyKeys.Checkpoint,
                                            RoamingNetworkHistory.PropertyKeys.Attestations,
                                            RoamingNetworkHistory.KeyStatementsJSONProperty);

        /// <summary>
        /// The hash algorithm of a pruned base: left out, the one of the first effective tree of its commit (10.6); null is
        /// not left out.
        /// </summary>
        private static Boolean TryGetHashAlgorithm(JObject                           Base,
                                                   RoamingNetworkCommit              Commit,
                                                   out ETagHashAlgorithm             HashAlgorithm,
                                                   [NotNullWhen(false)] out String?  ErrorResponse)
        {

            ETagHashAlgorithm? hashAlgorithm = Base.TryGetValue("hashAlgorithm", out var given)
                                                   ? given.Type == JTokenType.String && ETagHashAlgorithmExtensions.TryParse(given.Value<String>()!, out var givenAlgorithm)
                                                         ? givenAlgorithm
                                                         : null
                                                   : Commit.ETags.Where (eTag => eTag.Format == ETagFormat.EffectiveTree).
                                                                  Select(eTag => (ETagHashAlgorithm?) eTag.HashAlgorithm).
                                                                  FirstOrDefault();

            HashAlgorithm  = hashAlgorithm ?? default;
            ErrorResponse  = hashAlgorithm is null
                                 ? "Redacted archive segment base requires a valid 'hashAlgorithm'!"
                                 : null;

            return hashAlgorithm is not null;

        }

        #endregion

        #region (private static) TryPrune(Entity, Kind, EntityType, HashAlgorithm, TargetKeys, TargetIds, out Pruned, out ErrorResponse)

        /// <summary>
        /// Leave the targets below an entity of the base out of it, each child array given in any form (8.4): without some of
        /// its children a complete one becomes a partial one, a partial one loses their leaves, and one with nothing left is
        /// its root and size. The digest of the entity, and every audit path, stays what it was.
        /// </summary>
        /// <param name="Pruned">The entity without them; null when there is nothing to leave out.</param>
        private static Boolean TryPrune(JObject                           Entity,
                                        String                            Kind,
                                        String                            EntityType,
                                        ETagHashAlgorithm                 HashAlgorithm,
                                        HashSet<RoamingNetwork.MergeKey>  TargetKeys,
                                        HashSet<String>                   TargetIds,
                                        out JObject?                      Pruned,
                                        [NotNullWhen(false)] out String?  ErrorResponse)
        {

            Pruned         = null;
            ErrorResponse  = null;

            foreach (var childArray in POIEffectiveTree.ChildArraysOf(Kind))
            {

                var form      = Entity[childArray];
                var leaves    = (form as JObject)?[POIEffectiveTree.LeavesProperty] as JArray;
                var children  = form is JArray complete
                                    ? complete.OfType<JObject>().ToArray()
                                    : leaves?.OfType<JObject>().Select(leaf => leaf[POIEffectiveTree.EntityProperty]).OfType<JObject>().ToArray();

                // Left out, or given by its root and size only.
                if (children is null)
                    continue;

                var childType  = RoamingNetwork.ChildrenOf(EntityType).First(child => child.Key == childArray).Type;
                var kept       = new List<(Int32 Position, JObject Entity)>(children.Length);
                var anyPruned  = false;

                for (var position = 0; position < children.Length; position++)
                {

                    var child = children[position];

                    if (TextOf(child, POIEffectiveTree.PropertyKeys.Id) is String childId &&
                        (TargetIds.Contains(childId) || TargetKeys.Contains(RoamingNetwork.MergeKey.Of(childType, childId))))
                    {
                        anyPruned = true;
                        continue;
                    }

                    if (!TryPrune(child, childArray, childType, HashAlgorithm, TargetKeys, TargetIds, out var prunedChild, out ErrorResponse))
                        return false;

                    anyPruned |= prunedChild is not null;
                    kept.Add((position, prunedChild ?? child));

                }

                if (!anyPruned)
                    continue;

                // Of this child array alone: its root and size, and the hashes of its children where it is complete.
                var skeleton = new JObject(new JProperty(childArray, form!.DeepClone()));

                if (!POIEffectiveTree.TryDigest(skeleton, Kind, HashAlgorithm, KeepDepth: 1, childArray, out _, out var node, out ErrorResponse))
                    return false;

                JToken head = skeleton[childArray]!;
                Pruned ??= (JObject) Entity.DeepClone();

                if (kept.Count == 0)
                    Pruned[childArray] = head.DeepClone();

                else if (leaves is not null)
                    // The audit paths of what stays hold the hashes of what is erased.
                    Pruned[childArray] = new JObject(
                        new JProperty(POIEffectiveTree.SizeProperty,    head[POIEffectiveTree.SizeProperty]!.DeepClone()),
                        new JProperty(POIEffectiveTree.LeavesProperty,  new JArray(kept.Select(child => new JObject(
                            new JProperty(POIEffectiveTree.IndexProperty,      leaves[child.Position][POIEffectiveTree.IndexProperty]!.    DeepClone()),
                            new JProperty(POIEffectiveTree.AuditPathProperty,  leaves[child.Position][POIEffectiveTree.AuditPathProperty]!.DeepClone()),
                            new JProperty(POIEffectiveTree.EntityProperty,     child.Entity.DeepClone())
                        ))))
                    );

                else
                {

                    var leafHashes = node!.Arrays[childArray].LeafHashes;

                    Pruned[childArray] = new JObject(
                        new JProperty(POIEffectiveTree.SizeProperty,    (UInt64) leafHashes.Count),
                        new JProperty(POIEffectiveTree.LeavesProperty,  new JArray(kept.Select(child => new JObject(
                            new JProperty(POIEffectiveTree.IndexProperty,      child.Position),
                            new JProperty(POIEffectiveTree.AuditPathProperty,  new JArray(POIMerkleTree.AuditPathOfLeafHashes(HashAlgorithm, leafHashes, child.Position).
                                                                                                        Select(hash => Convert.ToHexStringLower(hash)))),
                            new JProperty(POIEffectiveTree.EntityProperty,     child.Entity.DeepClone())
                        ))))
                    );

                }

            }

            return true;

        }

        #endregion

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
                                                    String                           What,
                                                    [NotNullWhen(false)] out String? ErrorResponse)
        {
            if (!HistoricalMeterEvidence.Only(RedObj, What, out ErrorResponse,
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
                    !HistoricalMeterEvidence.Only(entObj, "A redacted entity reference", out ErrorResponse, "entityType", "entityId"))
                {
                    ErrorResponse ??= "Invalid redacted entity reference!";
                    return false;
                }

                foreach (var property in new[] { "entityType", "entityId" })
                {

                    if (entObj[property] is JToken given && given.Type != JTokenType.String)
                    {
                        ErrorResponse = $"The property '{property}' must be a text!";
                        return false;
                    }

                    if (String.IsNullOrWhiteSpace(TextOf(entObj, property)))
                    {
                        ErrorResponse = "Invalid redacted entity reference!";
                        return false;
                    }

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

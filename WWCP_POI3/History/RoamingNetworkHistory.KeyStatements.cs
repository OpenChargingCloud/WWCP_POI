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

using Newtonsoft.Json.Linq;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The key statements of the operator of the roaming network of a history, one after the other (SPECIFICATION.md,
    /// section 8.6, Succession): who holds its identity keys, and how many of them decide, changes with its change sets,
    /// a holder joining or leaving. A verifier that pinned a trust anchor some time ago follows them from the keys it
    /// trusts to those of the head (RoamingNetworkKeyStatement.TryVerifyChain), without replaying the history.
    /// </summary>
    public sealed partial class RoamingNetworkHistory
    {

        #region Data

        /// <summary>
        /// The most key statements given at once: whoever asks is not known, and what it is given grows with every
        /// change of the holders.
        /// </summary>
        public const Int32  DefaultMaxKeyStatements  = 100;

        /// <summary>
        /// The JSON key of retained key statements in a snapshot.
        /// </summary>
        internal const String KeyStatementsJSONProperty = "keyStatements";

        /// <summary>
        /// Historical key statements retained before older commits were compacted away or carried across epoch handoffs
        /// (SPECIFICATION.md, sections 8.6, 8.8 point 9, 10.6 and 11.4).
        /// </summary>
        private readonly List<RoamingNetworkKeyStatement> retainedKeyStatements = [];
        private readonly Lock                             keyStatementRetentionLock = new ();

        #endregion

        #region KeyStatements(MaxCount = DefaultMaxKeyStatements)

        /// <summary>
        /// The key statements of the operator of the roaming network this history knows of, the oldest first, the one of
        /// its head last, each once: retained statements from compacted commits and preceding epochs first, then those the
        /// commits the head follows stated since, and the one of the head. Pass <c>0</c> for <paramref name="MaxCount"/> to
        /// return every statement without truncation.
        /// </summary>
        /// <param name="MaxCount">The maximum number of key statements to return, the latest ones (0 = all).</param>
        public IReadOnlyList<RoamingNetworkKeyStatement> KeyStatements(Int32 MaxCount = DefaultMaxKeyStatements)
        {

            var head = Head;

            return KeyStatementsUpTo(head.Commit.Id, head.RoamingNetwork, MaxCount);

        }

        /// <summary>
        /// The key statements as KeyStatements(…) gives them, but up to the given commit instead of the head: those of commits
        /// it does not follow are left out.
        /// </summary>
        /// <param name="CommitId">The commit, the head or another one held here.</param>
        /// <param name="Version">The version of the commit.</param>
        /// <param name="MaxCount">The maximum number of key statements to return, the latest ones (0 = all).</param>
        private IReadOnlyList<RoamingNetworkKeyStatement> KeyStatementsUpTo(RoamingNetworkCommit_Id  CommitId,
                                                                            RoamingNetwork           Version,
                                                                            Int32                    MaxCount)
        {

            var view        = View;
            var followed    = view.Ancestors(CommitId);
            var statements  = new List<RoamingNetworkKeyStatement>();

            lock (keyStatementRetentionLock)
            {
                foreach (var retained in retainedKeyStatements)
                    if (statements.Count == 0 || !Same(statements[^1], retained))
                        statements.Add(retained);
            }

            void Add(JToken? JSON)
            {

                if (JSON is JObject json &&
                    RoamingNetworkKeyStatement.TryParse(json, out var keyStatement, out _) &&
                    (statements.Count == 0 || !Same(statements[^1], keyStatement)))
                {
                    statements.Add(keyStatement);
                }

            }

            foreach (var commit in view.Commits)
            {

                if (commit.ChangeSet is null || !followed.Contains(commit.Id))
                    continue;

                foreach (var change in commit.ChangeSet.Changes)
                {

                    if (change.EntityType   != nameof(RoamingNetworkOperator)                    ||
                        change.PropertyName != RoamingNetworkOperator.PropertyKeys.KeyStatement  ||
                        change.IsElementChange)
                    {
                        continue;
                    }

                    // The statement before the first change this history holds, as that change found it.
                    if (statements.Count == 0)
                        Add(change.OldValue);

                    Add(change.NewValue);

                }

            }

            // Always the last: the one of the commit, as its version states it.
            if (Version.Operator?.KeyStatement is RoamingNetworkKeyStatement current &&
                (statements.Count == 0 || !Same(statements[^1], current)))
            {
                statements.Add(current);
            }

            return MaxCount > 0 && statements.Count > MaxCount
                       ? statements.GetRange(statements.Count - MaxCount, MaxCount)
                       : statements;

        }

        /// <summary>
        /// Merge ordered key-statement lists across epochs or snapshots, deduplicating adjacent identical statements.
        /// </summary>
        public static IReadOnlyList<RoamingNetworkKeyStatement> MergeKeyStatements(IEnumerable<IEnumerable<RoamingNetworkKeyStatement>> Sources,
                                                                                   Int32                                                MaxCount = DefaultMaxKeyStatements)
        {
            var merged = new List<RoamingNetworkKeyStatement>();
            foreach (var source in Sources ?? [])
                foreach (var statement in source ?? [])
                    if (statement is not null && (merged.Count == 0 || !Same(merged[^1], statement)))
                        merged.Add(statement);

            return MaxCount > 0 && merged.Count > MaxCount
                       ? merged.GetRange(merged.Count - MaxCount, MaxCount)
                       : merged;
        }

        internal void RetainKeyStatementsBeforeCompaction(RoamingNetworkCommit NewRoot,
                                                          RoamingNetwork       RootVersion)
        {
            // Called while historyLock is held BEFORE dropped commits are cleared!
            var ancestors = Ancestors(NewRoot.Id);
            var combined  = new List<RoamingNetworkKeyStatement>();

            lock (keyStatementRetentionLock)
            {
                foreach (var r in retainedKeyStatements)
                    if (combined.Count == 0 || !Same(combined[^1], r))
                        combined.Add(r);

                void AddToken(JToken? JSON)
                {
                    if (JSON is JObject json &&
                        RoamingNetworkKeyStatement.TryParse(json, out var ks, out _) &&
                        (combined.Count == 0 || !Same(combined[^1], ks)))
                    {
                        combined.Add(ks);
                    }
                }

                foreach (var commit in commits)
                {
                    if (commit.ChangeSet is null || !ancestors.Contains(commit.Id))
                        continue;

                    foreach (var change in commit.ChangeSet.Changes)
                    {
                        if (change.EntityType   != nameof(RoamingNetworkOperator)                   ||
                            change.PropertyName != RoamingNetworkOperator.PropertyKeys.KeyStatement ||
                            change.IsElementChange)
                        {
                            continue;
                        }

                        if (combined.Count == 0)
                            AddToken(change.OldValue);

                        AddToken(change.NewValue);
                    }
                }

                if (RootVersion.Operator?.KeyStatement is RoamingNetworkKeyStatement rootKs &&
                    (combined.Count == 0 || !Same(combined[^1], rootKs)))
                {
                    combined.Add(rootKs);
                }

                retainedKeyStatements.Clear();
                retainedKeyStatements.AddRange(combined);
            }
        }

        internal JArray? RetainedKeyStatementsJSON()
        {
            lock (keyStatementRetentionLock)
            {
                return retainedKeyStatements.Count > 0
                           ? new JArray(retainedKeyStatements.Select(s => s.ToJSON(Embedded: true)))
                           : null;
            }
        }

        internal Boolean TryTakeRetainedKeyStatements(JToken?                              JSON,
                                                      [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out String? ErrorResponse)
        {
            ErrorResponse = null;

            if (JSON is null || JSON.Type == JTokenType.Null)
                return true;

            if (JSON is not JArray arr)
            {
                ErrorResponse = "The keyStatements of a snapshot must be a JSON array!";
                return false;
            }

            var parsed = new List<RoamingNetworkKeyStatement>(arr.Count);
            foreach (var item in arr)
            {
                String? ksError = null;
                if (item is not JObject obj ||
                    !RoamingNetworkKeyStatement.TryParse(obj, out var ks, out ksError))
                {
                    ErrorResponse = $"Invalid keyStatement in snapshot: {ksError ?? "must be a JSON object"}";
                    return false;
                }

                if (ks.RoamingNetworkId != RoamingNetworkId)
                {
                    ErrorResponse = $"Snapshot keyStatement names '{ks.RoamingNetworkId}', not '{RoamingNetworkId}'!";
                    return false;
                }

                if (parsed.Count == 0 || !Same(parsed[^1], ks))
                    parsed.Add(ks);
            }

            lock (keyStatementRetentionLock)
            {
                retainedKeyStatements.Clear();
                retainedKeyStatements.AddRange(parsed);
            }

            return true;
        }

        private static Boolean Same(RoamingNetworkKeyStatement  Left,
                                    RoamingNetworkKeyStatement  Right)

            => JToken.DeepEquals(Left.ToJSON(Embedded: true), Right.ToJSON(Embedded: true));

        #endregion

    }

}

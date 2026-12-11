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

using System.Diagnostics;

using NUnit.Framework;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// What loading a store again costs whose log holds merge commits, in a network of 50,000 EVSEs of 50 operators: a
    /// merge commit read from the store is applied to the version of its first parent, not merged once more. Run on
    /// purpose only, in Release:
    /// dotnet test -c Release --filter "FullyQualifiedName~ReloadCostBenchmark" --logger "console;verbosity=detailed"
    /// </summary>
    [TestFixture, Explicit]
    public class ReloadCostBenchmark
    {

        #region Data

        private static readonly DateTimeOffset  Created  = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

        #endregion

        #region Ms(Action)

        private static Double Ms(Action Action)
        {
            var stopwatch = Stopwatch.StartNew();
            Action();
            return stopwatch.Elapsed.TotalMilliseconds;
        }

        #endregion


        #region A_store_with_merge_commits_is_loaded_again(Merges)

        [TestCase(24)]
        public void A_store_with_merge_commits_is_loaded_again(Int32 Merges)
        {

            var store    = new RoamingNetworkHistoryMemoryStore();
            var history  = RoamingNetworkHistory.Start(CommitCostBenchmark.Network(50, 50, false), Store: store);
            var minutes  = 0;

            RoamingNetworkChangeSet ChangeOf(RoamingNetwork Version, Int32 Operator)
            {
                var chargingStationOperator = Version.ChargingStationOperators[Operator];
                var evse                    = chargingStationOperator.ChargingPools.First().EVSEs.First();
                return Version.CreateChangeSet([ RoamingNetworkChange.UpdateProperty(evse, "maxVoltage", null, 400 + (++minutes)) ],
                                               CreatedAt: Created.AddMinutes(++minutes)).
                               SignedBy(TestParties.Party(chargingStationOperator.Id));
            }

            for (var merge = 0; merge < Merges; merge++)
            {

                var before = history.Head.RoamingNetwork;

                // One change on the head, one of another operator on the version before it: merged.
                Assert.That(history.Commit(ChangeOf(before,                      (2 * merge)     % 50)).IsCommitted);
                Assert.That(history.Commit(ChangeOf(before,                      (2 * merge + 1) % 50)).IsCommitted);
                Assert.That(history.Head.Commit.IsMerge, Is.True);

            }

            // Its base alone, read as the store reads it.
            var content  = store.Load()!;
            content.Base.Remove(RoamingNetworkHistory.PropertyKeys.RuntimeStatus);

            var baseOnly = Ms(() => Assert.That(RoamingNetworkHistory.TryFromSnapshot(content.Base, out _, out var error), Is.True, error));

            RoamingNetworkHistory? loaded = null;

            var load     = Ms(() => Assert.That(RoamingNetworkHistory.TryLoad(store, out loaded, out var error), Is.True, error));

            Assert.That(loaded!.Head.Commit.Id, Is.EqualTo(history.Head.Commit.Id));

            TestContext.Out.WriteLine($"50 operators of 50,000 EVSEs, {history.Count:N0} commits of which {Merges} merges: loaded again in {load,7:F0} ms, its base {baseOnly,7:F0} ms of it, its log {load - baseOnly,7:F0} ms");

        }

        #endregion

    }

}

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

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// A runtime status schedule keeps its entries the latest first, each timestamp once and only as many as it keeps;
    /// its current status is the latest one up to now, its next status the earliest one after now.
    /// </summary>
    [TestFixture]
    public class RuntimeStatusScheduleTests
    {

        private static readonly DateTimeOffset Now = Timestamp.Now;


        #region Entries_the_latest_first()

        [Test]
        public void Entries_the_latest_first()
        {

            var schedule = new RuntimeStatusSchedule<String>();

            schedule.Insert("b", Now.AddHours(-2));
            schedule.Insert("d", Now.AddHours( 1));
            schedule.Insert("a", Now.AddHours(-3));
            schedule.Insert("c", Now.AddHours(-1));
            schedule.Insert("e", Now.AddHours( 2));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(schedule.Select(status => status.Value),  Is.EqualTo(new[] { "e", "d", "c", "b", "a" }));
                Assert.That(schedule.CurrentValue,                    Is.EqualTo("c"));
                Assert.That(schedule.NextStatus?.Value,               Is.EqualTo("d"));
            }

        }

        #endregion

        #region A_timestamp_once()

        /// <summary>
        /// An entry of a timestamp already held replaces it; one repeating the value in effect right before it is left out.
        /// </summary>
        [Test]
        public void A_timestamp_once()
        {

            var schedule = new RuntimeStatusSchedule<String>();

            schedule.Insert("a", Now.AddHours(-2));
            schedule.Insert("b", Now.AddHours(-1));
            schedule.Insert("x", Now.AddHours(-1));
            schedule.Insert("a", Now.AddHours(-1.5));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(schedule.Select(status => status.Value),  Is.EqualTo(new[] { "x", "a" }));
                Assert.That(schedule.CurrentValue,                    Is.EqualTo("x"));
                Assert.That(schedule.NextStatus,                      Is.Null);
            }

        }

        #endregion

        #region Only_as_many_as_it_keeps()

        /// <summary>
        /// The latest ones: an entry older than all it keeps is not kept.
        /// </summary>
        [Test]
        public void Only_as_many_as_it_keeps()
        {

            var schedule = new RuntimeStatusSchedule<String>(MaxStatusListSize: 2);

            schedule.Insert("b", Now.AddHours(-2));
            schedule.Insert("c", Now.AddHours(-1));
            schedule.Insert("d", Now.AddHours( 1));
            schedule.Insert("a", Now.AddHours(-3));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(schedule.Select(status => status.Value),  Is.EqualTo(new[] { "d", "c" }));
                Assert.That(schedule.CurrentValue,                    Is.EqualTo("c"));
                Assert.That(schedule.NextStatus?.Value,               Is.EqualTo("d"));
            }

        }

        #endregion

    }

}

/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Styx <https://www.github.com/Vanaheimr/Styx>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Collections;

#endregion

using org.GraphDefined.Vanaheimr.Illias;

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The operational schedule being updated.
    /// </summary>
    public enum POIRuntimeStatusKind { Status, AdminStatus, EnergyStatus, PriceStatus }

    /// <summary>
    /// Insert a status entry or explicitly replace its entire history with one entry.
    /// </summary>
    public enum POIRuntimeUpdateMode { Insert, ReplaceHistory }


    /// <summary>
    /// A list of timestamped status entries.
    /// </summary>
    /// <typeparam name="T">The type of the status entries.</typeparam>
    public class RuntimeStatusSchedule<T> : IEnumerable<Timestamped<T>>
    {

        #region Data

        /// <summary>
        /// The maximum size of the status history.
        /// </summary>
        public const UInt16 DefaultMaxStatusListSize = 100;

        private readonly List<Timestamped<T>> statusSchedule;

        #endregion

        #region Helpers

        private IEnumerable<Timestamped<T>> Normalize(IEnumerable<Timestamped<T>> StatusList)

            => StatusList.
                   GroupBy(status => status.Timestamp.UtcDateTime.Ticks).
                   Select (group  => group.Last()).
                   OrderByDescending(status => status.Timestamp).
                   Take(MaxStatusHistorySize);

        #endregion

        #region Properties

        #region CurrentStatus

        private Timestamped<T> currentStatus;

        /// <summary>
        /// The current status.
        /// </summary>
        public Timestamped<T> CurrentStatus

            => CheckCurrentStatus();

        #endregion

        #region CurrentValue

        /// <summary>
        /// The current status value.
        /// </summary>
        public T CurrentValue

            => CheckCurrentStatus().Value;

        #endregion

        #region NextStatus

        private Timestamped<T>? nextStatus;

        /// <summary>
        /// The next status.
        /// </summary>
        public Timestamped<T>? NextStatus
        {
            get
            {
                CheckCurrentStatus();
                return nextStatus;
            }
        }

        #endregion


        #region MaxStatusHistorySize

        /// <summary>
        /// The maximum number of stored status entries.
        /// </summary>
        public UInt16 MaxStatusHistorySize { get; internal set; }

        #endregion

        #endregion

        #region Events

        /// <summary>
        /// A delegate called whenever the current status changed.
        /// </summary>
        /// <param name="Timestamp">The timestamp when this change was detected.</param>
        /// <param name="EventTrackingId">An event tracking identification for correlating this request with other events.</param>
        /// <param name="RuntimeStatusSchedule">The status schedule.</param>
        /// <param name="NewStatus">The new timestamped status.</param>
        /// <param name="OldStatus">The old timestamped status.</param>
        /// <param name="DataSource">An optional data source or context for the status update.</param>
        public delegate Task OnStatusChangedDelegate(DateTimeOffset     Timestamp,
                                                     EventTracking_Id   EventTrackingId,
                                                     RuntimeStatusSchedule<T>  RuntimeStatusSchedule,
                                                     Timestamped<T>     NewStatus,
                                                     Timestamped<T>     OldStatus,
                                                     Context?           DataSource);

        /// <summary>
        /// An event fired whenever the current status changed.
        /// </summary>
        public event OnStatusChangedDelegate? OnStatusChanged;

        #endregion

        #region Constructor(s)

        #region RuntimeStatusSchedule(               MaxStatusListSize = DefaultMaxStatusListSize)

        /// <summary>
        /// Create a new status schedule.
        /// </summary>
        /// <param name="MaxStatusListSize">The maximum number of stored status entries.</param>
        public RuntimeStatusSchedule(UInt16 MaxStatusListSize = DefaultMaxStatusListSize)
        {

            this.MaxStatusHistorySize  = MaxStatusListSize;
            this.statusSchedule        = new List<Timestamped<T>>();

        }

        #endregion

        #region RuntimeStatusSchedule(InitialValue,  MaxStatusListSize = DefaultMaxStatusListSize)

        /// <summary>
        /// Create a new status schedule.
        /// </summary>
        /// <param name="InitialValue">An initial value.</param>
        /// <param name="MaxStatusListSize">The maximum number of stored status entries.</param>
        public RuntimeStatusSchedule(T      InitialValue,
                              UInt16 MaxStatusListSize = DefaultMaxStatusListSize)

            : this(MaxStatusListSize)

        {

            statusSchedule.Add(InitialValue);
            CheckCurrentStatus();

        }


        /// <summary>
        /// Create a new status schedule.
        /// </summary>
        /// <param name="InitialValue">An initial timestamped value.</param>
        /// <param name="MaxStatusListSize">The maximum number of stored status entries.</param>
        public RuntimeStatusSchedule(Timestamped<T>  InitialValue,
                              UInt16          MaxStatusListSize = DefaultMaxStatusListSize)

            : this(MaxStatusListSize)

        {

            statusSchedule.Add(InitialValue);
            CheckCurrentStatus();

        }

        #endregion

        #region RuntimeStatusSchedule(InitialValues, MaxStatusListSize = DefaultMaxStatusListSize)

        /// <summary>
        /// Create a new status schedule.
        /// </summary>
        /// <param name="InitialValues">Initial values.</param>
        /// <param name="MaxStatusListSize">The maximum number of stored status entries.</param>
        public RuntimeStatusSchedule(IEnumerable<T>  InitialValues,
                              UInt16          MaxStatusListSize = DefaultMaxStatusListSize)

            : this(MaxStatusListSize)

        {

            if (InitialValues.IsNeitherNullNorEmpty())
            {
                var Now = Timestamp.Now;
                statusSchedule.AddRange(InitialValues.Select(_ => new Timestamped<T>(Now, _)));
                statusSchedule.Sort((Status1, Status2) => Status2.Timestamp.CompareTo(Status1.Timestamp));
                CheckCurrentStatus();
            }

        }


        /// <summary>
        /// Create a new status schedule.
        /// </summary>
        /// <param name="InitialValues">Initial timestamped values.</param>
        /// <param name="MaxStatusListSize">The maximum number of stored status entries.</param>
        public RuntimeStatusSchedule(IEnumerable<Timestamped<T>>  InitialValues,
                              UInt16                       MaxStatusListSize = DefaultMaxStatusListSize)

            : this(MaxStatusListSize)

        {

            if (InitialValues.IsNeitherNullNorEmpty())
            {
                statusSchedule.AddRange(Normalize(InitialValues));
                CheckCurrentStatus();
            }

        }

        #endregion

        #endregion


        #region Insert(NewStatus, DataSource = null)

        /// <summary>
        /// Insert a new status entry.
        /// </summary>
        /// <param name="NewStatus">A new status.</param>
        public RuntimeStatusSchedule<T> Insert(T         NewStatus,
                                        Context?  DataSource   = null)

            => Insert(NewStatus,
                      Timestamp.Now,
                      DataSource);

        #endregion

        #region Insert(NewTimestampedStatus, DataSource = null)

        /// <summary>
        /// Insert a new status entry.
        /// </summary>
        /// <param name="NewTimestampedStatus">A new timestamped status.</param>
        public RuntimeStatusSchedule<T> Insert(Timestamped<T>  NewTimestampedStatus,
                                        Context?        DataSource   = null)

            => Insert(NewTimestampedStatus.Value,
                      NewTimestampedStatus.Timestamp,
                      DataSource);

        #endregion

        #region Insert(Value, Timestamp, DataSource = null)

        /// <summary>
        /// Insert a new status entry.
        /// </summary>
        /// <param name="Value">The value of the new status entry.</param>
        /// <param name="Timestamp">The timestamp of the new status entry.</param>
        /// <param name="DataSource">An optional data source or context for the status update.</param>
        public RuntimeStatusSchedule<T> Insert(T               Value,
                                        DateTimeOffset  Timestamp,
                                        Context?        DataSource   = null)
        {

            lock (statusSchedule)
            {

                // An empty schedule has no status to bring up to date.
                if (statusSchedule.Count > 0)
                    CheckCurrentStatus();

                // Ignore 'insert' if it repeats the value in effect right before it,
                // unless it replaces an entry having the same timestamp
                Timestamped<T>? previousStatus  = null;
                var             replacesStatus  = false;

                foreach (var status in statusSchedule)
                {
                    if (status.Timestamp == Timestamp)
                        replacesStatus = true;
                    else if (status.Timestamp < Timestamp &&
                             (previousStatus is null || status.Timestamp > previousStatus.Value.Timestamp))
                        previousStatus = status;
                }

                if (replacesStatus         ||
                    previousStatus is null ||
                    !EqualityComparer<T>.Default.Equals(Value, previousStatus.Value.Value))
                {

                    var oldStatus          = currentStatus;

                    // Remove any old status having the same timestamp!
                    statusSchedule.RemoveAll(status => status.Timestamp == Timestamp);

                    // In its place among the others, the latest first, as a stable ordering by their timestamps puts it,
                    // and only as many as are kept.
                    var index = 0;

                    while (index < statusSchedule.Count && statusSchedule[index].Timestamp > Timestamp)
                        index++;

                    statusSchedule.Insert(index, new Timestamped<T>(Timestamp, Value));

                    if (statusSchedule.Count > MaxStatusHistorySize)
                        statusSchedule.RemoveRange(MaxStatusHistorySize, statusSchedule.Count - MaxStatusHistorySize);

                    // Will also call the change-events!
                    CheckCurrentStatus(
                        null,
                        DataSource
                    );

                }

            }

            return this;

        }

        #endregion

        #region Insert (StatusList, DataSource = null)

        /// <summary>
        /// Insert the given enumeration of status entries.
        /// </summary>
        /// <param name="StatusList">An enumeration of status entries.</param>
        /// <param name="DataSource">An optional data source or context for the status update.</param>
        public RuntimeStatusSchedule<T> Insert(IEnumerable<Timestamped<T>>  StatusList,
                                        Context?                     DataSource   = null)
        {

            lock (statusSchedule)
            {

                var oldStatus          = currentStatus;

                // Remove any old status having the same timestamp!
                var newStatusSchedule  = Normalize(statusSchedule.Concat(StatusList)).
                                             ToArray();

                statusSchedule.Clear();
                statusSchedule.AddRange(newStatusSchedule);

                CheckCurrentStatus(oldStatus,
                                   DataSource);

            }

            return this;

        }

        #endregion

        #region Set    (StatusList, ChangeMethod = Replace, DataSource = null)

        /// <summary>
        /// Set the given enumeration of status entries.
        /// </summary>
        /// <param name="StatusList">An enumeration of status entries.</param>
        /// <param name="ChangeMethod">A change method.</param>
        /// <param name="DataSource">An optional data source or context for the status update.</param>
        public RuntimeStatusSchedule<T> Set(IEnumerable<Timestamped<T>>  StatusList,
                                     ChangeMethods                ChangeMethod   = ChangeMethods.Replace,
                                     Context?                     DataSource     = null)

            => ChangeMethod == ChangeMethods.Insert
                   ? Insert (StatusList, DataSource)
                   : Replace(StatusList, DataSource);

        #endregion

        #region Replace(StatusList, DataSource = null)

        /// <summary>
        /// Insert the given enumeration of status entries.
        /// </summary>
        /// <param name="StatusList">An enumeration of status entries.</param>
        /// <param name="DataSource">An optional data source or context for the status update.</param>
        public RuntimeStatusSchedule<T> Replace(IEnumerable<Timestamped<T>>  StatusList,
                                         Context?                     DataSource   = null)
        {

            lock (statusSchedule)
            {

                var oldStatus          = currentStatus;

                // Remove any status having the same timestamp!
                var newStatusSchedule  = Normalize(StatusList).
                                             ToArray();

                statusSchedule.Clear();
                statusSchedule.AddRange(newStatusSchedule);

                CheckCurrentStatus(oldStatus,
                                   DataSource);

            }

            return this;

        }

        #endregion


        #region (private) CheckCurrentStatus(OldStatus = null, DataSource = null)

        private Timestamped<T> CheckCurrentStatus(Timestamped<T>?  OldStatus    = null,
                                                  Context?         DataSource   = null)
        {

            // The old status, the check and the change events all under the lock: a reader taking the old status
            // before a concurrent insert, and checking after it, would tell of the change of the insert once more.
            lock (statusSchedule)
            {

                var oldStatus      = OldStatus ?? currentStatus;
                var now            = Timestamp.Now;

                // In one pass: the latest status up to now and the earliest one after it, the first of those having the
                // same timestamp, as a stable ordering by their timestamps finds them.
                Timestamped<T>? latest    = null;
                Timestamped<T>? earliest  = null;

                foreach (var status in statusSchedule)
                {
                    if (status.Timestamp <= now)
                    {
                        if (latest is null || status.Timestamp > latest.Value.Timestamp)
                            latest   = status;
                    }
                    else if (earliest is null || status.Timestamp < earliest.Value.Timestamp)
                        earliest = status;
                }

                if (latest is Timestamped<T> current)
                    currentStatus  = current;

                    nextStatus     = earliest;

                if (!EqualityComparer<T>.Default.Equals(currentStatus.Value, oldStatus.Value))
                {

                    OnStatusChanged?.Invoke(
                        Timestamp.Now,
                        EventTracking_Id.New,
                        this,
                        currentStatus,
                        oldStatus,
                        DataSource
                    );

                    //DebugX.Log($"RuntimeStatusSchedule: Current status changed from '{oldStatus}' to '{currentStatus}'!");

                }

                return currentStatus;

            }

        }

        #endregion


        #region ApplyRuntimeUpdate(value, expected, mode)

        /// <summary>
        /// Check the current status and apply one runtime instruction under the mutation lock.
        /// </summary>
        internal void ApplyRuntimeUpdate(Timestamped<T> value, Timestamped<T>? expected, POIRuntimeUpdateMode mode)
        {
            lock (statusSchedule)
            {

                if (mode == POIRuntimeUpdateMode.ReplaceHistory && value.Timestamp > Timestamp.Now)
                    throw new ArgumentException("Replacing a history requires a current or historical entry; insert future scheduled entries instead.");

                var actual = CheckCurrentStatus();
                if (expected is { } prior &&
                    (actual.Timestamp != prior.Timestamp || !EqualityComparer<T>.Default.Equals(actual.Value, prior.Value)))
                    throw new InvalidOperationException("Runtime status precondition failed.");

                if (mode == POIRuntimeUpdateMode.ReplaceHistory)
                    Replace([value]);
                else
                    Insert([value]);

            }
        }

        #endregion

        #region (internal) HasStatusAtOrBefore(At)

        /// <summary>
        /// Whether a status of the schedule is in effect at the given time or before: without the sorted copy enumerating
        /// it takes.
        /// </summary>
        /// <param name="At">The time.</param>
        internal Boolean HasStatusAtOrBefore(DateTimeOffset At)
        {
            lock (statusSchedule)
            {
                foreach (var status in statusSchedule)
                    if (status.Timestamp <= At)
                        return true;
            }
            return false;
        }

        #endregion

        #region IEnumerable<Timestamped<T>> Members

        /// <summary>
        /// Return a detached status enumerator captured under the schedule's mutation lock.
        /// </summary>
        public IEnumerator<Timestamped<T>> GetEnumerator()
        {
            Timestamped<T>[] snapshot;
            lock (statusSchedule)
                snapshot = statusSchedule.OrderByDescending(status => status.Timestamp).ToArray();
            return ((IEnumerable<Timestamped<T>>) snapshot).GetEnumerator();
        }

        /// <summary>
        /// Return a detached status enumerator captured under the schedule's mutation lock.
        /// </summary>
        IEnumerator IEnumerable.GetEnumerator()
            => GetEnumerator();

        #endregion

        #region (override) ToString()

        /// <summary>
        /// Return a text representation of this object.
        /// </summary>
        public override String ToString()

            => currentStatus.ToString();

        #endregion

    }

}

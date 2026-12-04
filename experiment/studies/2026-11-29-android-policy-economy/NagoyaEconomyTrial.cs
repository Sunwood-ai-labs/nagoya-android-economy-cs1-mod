using System;
using System.Globalization;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using System.Text;
using ColossalFramework.Math;
using ICities;

namespace SkylinesAgentBridge
{
    public sealed class NagoyaEconomyTrialTick : ThreadingExtensionBase
    {
        public override void OnAfterSimulationFrame()
        {
            if (NagoyaEconomyTrial.Enabled) NagoyaEconomyTrial.OnFrame();
        }
    }

    internal static class NagoyaEconomyTrial
    {
        private const string Source = "Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-38-CoCreation";
        internal static readonly bool Enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-citywide-economy") >= 0;
        private const long OpeningCashRaw = 150000000;
        private const uint CheckpointFrames = 17555;
        private const uint DurationFrames = 3 * CheckpointFrames;
        private static bool funded;
        private static bool running;
        private static bool completed;
        private static uint start;
        private static uint end;
        private static long cashBeforeGrant;
        private static string opening;
        private static string closing;
        private static string day30, day60;
        private static uint nextPeopleFrame;

        private static bool IsTrial
        {
            get { return Enabled && NagoyaMapJob.CanEditNativeMap && NagoyaMapJob.RequestedMap == Source; }
        }

        internal static CommandResult Prepare()
        {
            if (!IsTrial || !SimulationManager.instance.SimulationPaused || funded)
                return CommandResult.Fail("The exact paused Nagoya checkpoint is required. Opening funds can be set once.");
            EconomyManager economy = EconomyManager.instance;
            cashBeforeGrant = economy.InternalCashAmount;
            long credit = OpeningCashRaw - cashBeforeGrant;
            if (credit < 0 || credit > int.MaxValue)
                return CommandResult.Fail("Opening funds are outside the native one-time grant limit.");
            if (credit != 0)
                economy.AddResource(EconomyManager.Resource.RewardAmount, (int)credit,
                    ItemClass.Service.None, ItemClass.SubService.None, ItemClass.Level.None);
            if (economy.InternalCashAmount != OpeningCashRaw)
                return CommandResult.Fail("Native opening cash did not reach the common balance.");
            funded = true;
            return State();
        }

        internal static CommandResult Start()
        {
            var simulation = SimulationManager.instance;
            if (!IsTrial || !funded || running || completed || !simulation.SimulationPaused ||
                ZoneManager.instance.m_fullDemand || EconomyManager.instance.InternalCashAmount != OpeningCashRaw)
                return CommandResult.Fail("The prepared and paused experiment is required.");
            start = simulation.m_currentFrameIndex;
            BeginPeople();
            nextPeopleFrame = start + 585;
            opening = Snapshot();
            running = true;
            simulation.ForcedSimulationPaused = false;
            simulation.SelectedSimulationSpeed = 3;
            simulation.SimulationPaused = false;
            return State();
        }

        internal static void OnFrame()
        {
            var simulation = SimulationManager.instance;
            if (!running) return;
            uint frame = simulation.m_currentFrameIndex;
            uint elapsed = unchecked(frame - start);
            if (frame >= nextPeopleFrame || elapsed == CheckpointFrames || elapsed == 2 * CheckpointFrames || elapsed == DurationFrames)
            {
                SamplePeople(frame);
                if (frame >= nextPeopleFrame) nextPeopleFrame += 585;
            }
            if (elapsed == CheckpointFrames) day30 = Snapshot();
            if (elapsed == 2 * CheckpointFrames) day60 = Snapshot();
            if (elapsed < DurationFrames) return;
            simulation.SimulationPaused = true;
            end = simulation.m_currentFrameIndex;
            closing = Snapshot();
            completed = true;
            running = false;
        }

        internal static CommandResult State()
        {
            if (!IsTrial) return CommandResult.Fail("The citywide economy experiment is unavailable for this save.");
            var s = SimulationManager.instance;
            var cash = EconomyManager.instance;
            return CommandResult.FromJson("{\"ok\":true,\"map\":\"" + Source + "\",\"funded\":" + JsonUtil.Bool(funded) +
                ",\"running\":" + JsonUtil.Bool(running) + ",\"completed\":" + JsonUtil.Bool(completed) +
                ",\"startFrame\":" + start + ",\"endFrame\":" + end + ",\"frame\":" + s.m_currentFrameIndex +
                ",\"durationFrames\":" + DurationFrames + ",\"paused\":" + JsonUtil.Bool(s.SimulationPaused) +
                ",\"fullDemand\":" + JsonUtil.Bool(ZoneManager.instance.m_fullDemand) +
                ",\"constructionProbe\":" + cash.PeekResource(EconomyManager.Resource.Construction, int.MaxValue) +
                ",\"cashBeforeGrantRaw\":" + cashBeforeGrant + ",\"currentCashRaw\":" + cash.InternalCashAmount +
                ",\"opening\":" + (opening ?? "null") + ",\"day30\":" + (day30 ?? "null") + ",\"day60\":" + (day60 ?? "null") +
                ",\"closing\":" + (closing ?? "null") + "}");
        }

        private static string Snapshot()
        {
            var sim = SimulationManager.instance;
            var economy = EconomyManager.instance;
            long taxAndTransit = 0;
            long operatingExpenses = 0;
            foreach (ItemClass.Service service in Enum.GetValues(typeof(ItemClass.Service)))
            {
                if (service == ItemClass.Service.None) continue;
                long income, expenses;
                economy.GetIncomeAndExpenses(service, ItemClass.SubService.None, ItemClass.Level.None, out income, out expenses);
                if (service == ItemClass.Service.Residential || service == ItemClass.Service.Commercial ||
                    service == ItemClass.Service.Industrial || service == ItemClass.Service.Office ||
                    service == ItemClass.Service.PublicTransport) taxAndTransit += income;
                operatingExpenses += expenses;
            }
            return "{\"frame\":" + sim.m_currentFrameIndex + ",\"frameTime\":\"" +
                sim.FrameToTime(sim.m_currentFrameIndex).ToString("s",CultureInfo.InvariantCulture) +
                "\",\"buildIndex\":" + sim.m_currentBuildIndex + ",\"segments\":" + NetManager.instance.m_segmentCount +
                ",\"cashRaw\":" + economy.InternalCashAmount + ",\"taxAndTransitIncomeRaw\":" + taxAndTransit +
                ",\"operatingExpensesRaw\":" + operatingExpenses + ",\"loanExpensesRaw\":" + economy.GetLoanExpenses() +
                ",\"policyExpensesRaw\":" + economy.GetPolicyExpenses() + ",\"cityWork\":" + ReadCityWork() + ",\"people\":" + PeopleJson() + "}";
        }

        private static readonly Dictionary<uint, Person> people = new Dictionary<uint, Person>();
        private sealed class Person
        {
            internal ushort Work, OpeningWork;
            internal bool EverLost, EverRehired, EverHiredFromOpening, Departed, Died, Released;
            internal uint GapStarted;
            internal int Lost, Hired, DirectSwitch;
            internal uint GapFrames;
        }

        private static bool IsResident(Citizen c)
        {
            return c.m_homeBuilding != 0 &&
                (c.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead)) == Citizen.Flags.Created;
        }

        private static ushort Work(Citizen c)
        {
            return (c.m_flags & Citizen.Flags.Student) != 0 ? (ushort)0 : c.m_workBuilding;
        }

        private static void BeginPeople()
        {
            people.Clear();
            var androidIds = NagoyaCoexistence.EconomyAndroidIds();
            var citizens = CitizenManager.instance.m_citizens.m_buffer;
            for (uint id = 1; id < citizens.Length; id++)
            {
                Citizen c = citizens[id];
                if (IsResident(c) && !androidIds.Contains(id))
                    people.Add(id, new Person { Work = Work(c), OpeningWork = Work(c) });
            }
            var hook = typeof(CitizenManager).GetMethod("ReleaseCitizenImplementation",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { typeof(uint), typeof(Citizen).MakeByRefType() }, null);
            if (hook == null) throw new MissingMethodException("Cannot distinguish released citizen IDs");
            var onRelease = typeof(NagoyaEconomyTrial).GetMethod("BeforeCitizenRelease", BindingFlags.Static | BindingFlags.NonPublic);
            new Harmony("sunwood.nagoya.economy-policy-census").Patch(hook, new HarmonyMethod(onRelease), null, null, null);
        }

        private static void BeforeCitizenRelease(uint __0)
        {
            Person p;
            if (!running || !people.TryGetValue(__0, out p)) return;
            p.Released = true;
            var citizen = CitizenManager.instance.m_citizens.m_buffer[__0];
            if ((citizen.m_flags & Citizen.Flags.Dead) != 0) p.Died = true;
        }

        private static void SamplePeople(uint frame)
        {
            var citizens = CitizenManager.instance.m_citizens.m_buffer;
            foreach (var pair in people)
            {
                Person p = pair.Value;
                if (p.Departed || p.Died) continue;
                Citizen c = citizens[pair.Key];
                if (p.Released || !IsResident(c))
                {
                    if (!p.Released && (c.m_flags & Citizen.Flags.Dead) != 0) p.Died = true;
                    p.Departed = !p.Died;
                    continue;
                }
                ushort work = Work(c);
                if (work == p.Work) continue;
                if (p.Work == 0)
                {
                    p.Hired++;
                    if (p.OpeningWork == 0) p.EverHiredFromOpening = true;
                    if (p.GapStarted != 0)
                    {
                        p.EverRehired = true;
                        p.GapFrames += frame - p.GapStarted;
                        p.GapStarted = 0;
                    }
                }
                else if (work == 0)
                {
                    p.Lost++;
                    p.EverLost = true;
                    p.GapStarted = frame;
                }
                else p.DirectSwitch++;
                p.Work = work;
            }
        }

        private static string PeopleJson()
        {
            int openingEmployed = 0, employed = 0, sameJob = 0, leftAlive = 0, died = 0, released = 0;
            int lostPeople = 0, rehiredPeople = 0, newlyHiredPeople = 0, switches = 0, hireEvents = 0, lossEvents = 0;
            long reemploymentGapFrames = 0;
            foreach (Person p in people.Values)
            {
                if (p.OpeningWork != 0) openingEmployed++;
                if (p.EverLost) lostPeople++;
                if (p.EverRehired) rehiredPeople++;
                if (p.EverHiredFromOpening) newlyHiredPeople++;
                switches += p.DirectSwitch;
                hireEvents += p.Hired;
                lossEvents += p.Lost;
                reemploymentGapFrames += p.GapFrames;
                if (p.Released) released++;
                if (p.Departed) leftAlive++;
                else if (p.Died) died++;
                else if (p.Work != 0)
                {
                    employed++;
                    if (p.Work == p.OpeningWork) sameJob++;
                }
            }
            return "{\"openingHumans\":" + people.Count + ",\"openingEmployed\":" + openingEmployed +
                ",\"employedAmongOpeningHumans\":" + employed + ",\"openingJobAtCheckpoint\":" + sameJob +
                ",\"leftResidentCohortWithoutObservedDeath\":" + leftAlive + ",\"observedDeaths\":" + died +
                ",\"releasedIds\":" + released + ",\"peopleObservedLosingJob\":" + lostPeople +
                ",\"peopleReemployedAfterObservedLoss\":" + rehiredPeople + ",\"peopleFirstHiredFromOpeningWithoutWork\":" + newlyHiredPeople +
                ",\"hireEvents\":" + hireEvents + ",\"lossEvents\":" + lossEvents +
                ",\"directWorkplaceChanges\":" + switches + ",\"reemploymentGapFrames\":" + reemploymentGapFrames +
                ",\"framesPerGameDay\":585}";
        }
        private sealed class Jobs
        {
            internal int Sites, Capacity, Workers, Vacancies, NoWorkerWarning, NoEducatedWorkerWarning;
        }

        private static string ReadCityWork()
        {
            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            var manager = CitizenManager.instance;
            var groups = new[] {new Jobs(),new Jobs(),new Jobs()};
            const Building.Flags live = Building.Flags.Created | Building.Flags.Completed | Building.Flags.Active;
            const Building.Flags discarded = Building.Flags.Abandoned | Building.Flags.Deleted;
            for (int index = 1; index < buildings.Length; index++)
            {
                var b = buildings[index];
                if ((b.m_flags & (live | discarded)) != live || b.Info == null) continue;
                var ai = b.Info.m_buildingAI as PrivateBuildingAI;
                if (ai == null) continue;
                var service = b.Info.m_class.m_service;
                int slot = service == ItemClass.Service.Industrial ? 0 : service == ItemClass.Service.Commercial ? 1 :
                    service == ItemClass.Service.Office ? 2 : -1;
                if (slot < 0) continue;
                int low, first, second, high;
                ai.CalculateWorkplaceCount((ItemClass.Level)b.m_level, new Randomizer(index),
                    b.Width, b.Length, out low, out first, out second, out high);
                int capacity = low + first + second + high;
                int workers = 0;
                uint id = b.m_citizenUnits;
                for (int step = 0; id != 0 && id < manager.m_units.m_buffer.Length && step < 512; step++)
                {
                    var unit = manager.m_units.m_buffer[id];
                    if ((unit.m_flags & CitizenUnit.Flags.Work) != 0 && unit.m_building == index)
                    {
                        for (int member = 0; member < 5; member++)
                        {
                            uint citizenId = unit.GetCitizen(member);
                            if (citizenId == 0 || citizenId >= manager.m_citizens.m_buffer.Length) continue;
                            var person = manager.m_citizens.m_buffer[citizenId];
                            if (person.m_workBuilding == index &&
                                (person.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead)) == Citizen.Flags.Created) workers++;
                        }
                    }
                    id = unit.m_nextUnit;
                }
                var jobs = groups[slot];
                jobs.Sites++;
                jobs.Capacity += capacity;
                jobs.Workers += workers;
                jobs.Vacancies += Math.Max(0, capacity-workers);
                if (!(b.m_problems & (Notification.Problem1.NoWorkers | Notification.Problem1.NoEducatedWorkers)).IsNone)
                    jobs.NoWorkerWarning++;
                if (!(b.m_problems & Notification.Problem1.NoEducatedWorkers).IsNone) jobs.NoEducatedWorkerWarning++;
            }
            var output = new StringBuilder("{");
            string[] names = {"industrial","commercial","office"};
            for (int i = 0; i < groups.Length; i++)
            {
                if (i != 0) output.Append(',');
                Jobs job = groups[i];
                output.Append('"').Append(names[i]).Append("\":{\"sites\":").Append(job.Sites)
                    .Append(",\"capacity\":").Append(job.Capacity).Append(",\"registeredWorkers\":").Append(job.Workers)
                    .Append(",\"vacancies\":").Append(job.Vacancies).Append(",\"workerWarnings\":").Append(job.NoWorkerWarning)
                    .Append(",\"educatedWorkerWarnings\":").Append(job.NoEducatedWorkerWarning).Append('}');
            }
            return output.Append('}').ToString();
        }
    }
}

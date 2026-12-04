using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SkylinesAgentBridge
{
    public sealed class ApiServer
    {
        private readonly AgentBridge bridge;
        private readonly int port;
        private TcpListener listener;
        private Thread thread;
        private volatile bool running;

        public ApiServer(AgentBridge bridge, int port)
        {
            this.bridge = bridge;
            this.port = port;
        }

        public bool IsRunning
        {
            get { return running; }
        }

        public void Start()
        {
            if (running)
            {
                return;
            }

            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            running = true;

            thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Name = "Skylines Agent Bridge API";
            thread.Start();

            Debug.Log("[SkylinesAgentBridge] API server listening on http://127.0.0.1:" + port);
        }

        private void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch (Exception ex)
                {
                    Debug.Log("[SkylinesAgentBridge] API accept failed: " + ex.Message);
                }
            }
        }

        private void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;

            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;

                NetworkStream stream = client.GetStream();
                HttpRequest request = HttpRequest.Read(stream);
                HttpResponse response = Route(request);
                response.Write(stream);
            }
            catch (Exception ex)
            {
                try
                {
                    HttpResponse.Json(500, "{\"ok\":false,\"error\":\"" + JsonUtil.Escape(ex.Message) + "\"}").Write(client.GetStream());
                }
                catch
                {
                }
            }
            finally
            {
                client.Close();
            }
        }

        private HttpResponse Route(HttpRequest request)
        {
            if(request.Method=="POST"&&request.Path=="/commands/release-metro-network") {
                CommandResult metroRelease=MetroReleaseCommands.Release(request.Body);
                return HttpResponse.Json(metroRelease.Ok?200:500,metroRelease.Json);
            }
            if (request.Method == "OPTIONS")
            {
                return HttpResponse.Json(200, "{\"ok\":true}");
            }

            if (request.Method == "GET" && request.Path == "/health")
            {
                return HttpResponse.Json(200, "{\"ok\":true,\"mod\":\"Skylines Agent Bridge\",\"levelLoaded\":" + JsonUtil.Bool(bridge.LevelLoaded) + ",\"port\":" + port + "}");
            }

            if(request.Method=="POST"&&request.Path=="/commands/nagoya-jr-utility-grid"){bool dry=JsonUtil.GetBool(request.Body,"dryRun",true);return RunNagoyaSimulationCommand(delegate{return NagoyaJrAcceptance.UtilityGrid(dry);});}
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-jr-test-trips"){string trip=request.Body;return RunNagoyaSimulationCommand(delegate{return NagoyaJrAcceptance.ResidentTrips(trip);});}
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-station-walk-tests")
                return RunNagoyaSimulationCommand(delegate{return NagoyaStationAccess.Begin(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-station-walk-tests")
                return RunNagoyaSimulationCommand(NagoyaStationAccess.Finish);
            if(request.Method=="GET"&&request.Path=="/state/nagoya-rail-borders")
                return RunNagoyaSimulationCommand(NagoyaRailBorders.Status);
            if(request.Method=="GET" && request.Path=="/state/nagoya-economy-trial")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.State);
            if(request.Method=="POST" && request.Path=="/commands/nagoya-economy-prepare")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.Prepare);
            if(request.Method=="POST" && request.Path=="/commands/nagoya-economy-start")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.Start);
            if(request.Method=="GET"&&request.Path=="/state/nagoya-coexistence")
                return RunNagoyaSimulationCommand(NagoyaCoexistence.Status);
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-survey")
                return RunNagoyaSimulationCommand(ZoneGroundCheck.Survey);
            if (request.Method == "POST" && request.Path == "/state/zone-ground-residents")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundCheck.Residents(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-growth")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundGrowth.Operate(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-max-demand")
                return RunNagoyaSimulationCommand(NagoyaMaxDemand.Begin);
            if (request.Method == "GET" && request.Path == "/state/nagoya-max-demand")
                return RunNagoyaSimulationCommand(NagoyaMaxDemand.Status);
            if (request.Method == "POST" && request.Path == "/state/nagoya-crossing-inspection")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundCheck.Inspect(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-restore-crossing-zone")
                return RunNagoyaSimulationCommand(NagoyaMaxDemand.RestoreCrossingZone);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-compact-zone-lots")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWideZoning.CompactLots(request.Body); });
            if (request.Method == "POST" && request.Path == "/state/nagoya-zone-gap-audit")
                return RunNagoyaSimulationCommand(NagoyaWideZoning.AuditZoneGaps);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-zone-gap-repair")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWideZoning.RepairZoneGap(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-zone-gap-strip")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWideZoning.AddZoneGapStrip(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-asphalt-seams")
                return RunNagoyaSimulationCommand(delegate { return NagoyaAsphaltSeams.Apply(request.Body); });
            if (request.Method == "GET" && request.Path == "/state/nagoya-asphalt-seams")
                return RunNagoyaSimulationCommand(NagoyaAsphaltSeams.State);
            if (request.Method == "POST" && request.Path == "/state/nagoya-paving-projection")
                return RunOnGameThread(request,delegate { return NagoyaPavingProjection.Read(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-zoned-asphalt")
                return RunNagoyaSimulationCommand(delegate { return NagoyaZonedAsphalt.Configure(request.Body); });
            if (request.Method == "POST" && request.Path == "/state/nagoya-zoned-asphalt")
                return RunNagoyaSimulationCommand(delegate { return NagoyaZonedAsphalt.Read(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-real-departure")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundGrowth.Depart(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-local-hiring")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundGrowth.LocalHire(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-test")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundCheck.Start(request.Body); });
            if (request.Method == "GET" && request.Path == "/state/zone-ground-test")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundCheck.Finish(false); });
            if (request.Method == "POST" && request.Path == "/commands/zone-ground-cleanup")
                return RunNagoyaSimulationCommand(delegate { return ZoneGroundCheck.Finish(true); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-96m-zoning")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWideZoning.ExtendTo96(request.Body); });
            if (request.Method == "GET" && request.Path == "/state/nagoya-96m-zoning")
                return RunNagoyaSimulationCommand(NagoyaWideZoning.Read96);
            if (request.Method == "POST" && request.Path == "/commands/dual-road-native-test")
                return RunNagoyaSimulationCommand(DualRoadNativeTest.Begin);
            if (request.Method == "POST" && request.Path == "/commands/dual-road-native-result")
                return RunNagoyaSimulationCommand(delegate { return DualRoadNativeTest.Finish(true); });
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-wide-zoning-probe")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWideZoning.ProbeTools(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-wide-zoning")
                return RunNagoyaSimulationCommand(NagoyaWideZoning.Read);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-wide-zoning-begin")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWideZoning.Begin(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-wide-zoning-advance")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWideZoning.Advance(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-zone-depth")
                return RunNagoyaSimulationCommand(NagoyaZoneDepth.Read);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-zone-depth")
                return RunNagoyaSimulationCommand(delegate{return NagoyaZoneDepth.Extend(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-paint-rear-zone")
                return RunNagoyaSimulationCommand(delegate{return NagoyaZoneDepth.Paint(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-office-trips")
                return RunNagoyaSimulationCommand(NagoyaOfficeCommutes.Read);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-recover-offices")
                return RunNagoyaSimulationCommand(delegate{return NagoyaOfficeRecovery.Apply(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-office-depart")
                return RunNagoyaSimulationCommand(delegate{return NagoyaOfficeCommutes.Depart(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-office-income")
                return RunNagoyaSimulationCommand(NagoyaOfficeIncome.Read);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-city-retail-roles")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCityRecovery.Policy(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-city-local-jobs")
                return RunNagoyaSimulationCommand(delegate{return NagoyaOfficeRecovery.RestoreLocalJobs(request.Body);});
            if(request.Method=="POST"&&request.Path=="/state/nagoya-city-recovery-services")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCityRecovery.InspectServices(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-city-recovery-services")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCityRecovery.PlaceServices(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-workplace-demand")
                return RunNagoyaSimulationCommand(NagoyaWorkplaces.Town);
            if(request.Method=="POST"&&request.Path=="/state/nagoya-workplace-sites")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWorkplaces.ReadSites(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-commission-office")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWorkplaces.CommissionOffice(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-office-commutes")
                return RunNagoyaSimulationCommand(delegate{return NagoyaWorkplaces.WorkerTrips(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-coexist-relations")
                return RunNagoyaSimulationCommand(NagoyaCoexistence.Relations);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-coexist-zones")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCoexistence.Zone(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-coexist-admit")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCoexistence.Admit(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-coexist-trial-jobs")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCoexistence.TrialJobs(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-coexist-view")
                return RunOnGameThread(request,delegate{return NagoyaCoexistence.View(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-landuse")
                return RunNagoyaSimulationCommand(delegate{return NagoyaLandUse.Apply(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-landuse-reclaim")
                return RunNagoyaSimulationCommand(delegate{return NagoyaLandUse.Reclaim(request.Body);});
            if(request.Method=="POST"&&request.Path=="/state/nagoya-landuse-frontage")
                return RunNagoyaSimulationCommand(delegate{return NagoyaLandUse.Frontage(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-refresh-rail-border")
                return RunNagoyaSimulationCommand(delegate{return NagoyaRailBorders.Refresh(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-station-concourse")
                return RunNagoyaSimulationCommand(delegate{return NagoyaStationAccess.BuildConcourse(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-real-names")
                return RunNagoyaSimulationCommand(delegate{return NagoyaRealNames.Apply(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-show-named-object")
                return RunOnGameThread(request,delegate{return NagoyaRealNames.Show(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-jr-commission"){int id=(int)JsonUtil.GetNumber(request.Body,"id",0f);return RunNagoyaSimulationCommand(delegate{return NagoyaHattaShops.CommissionJrPlatform(id);});}
            if(request.Method=="GET"&&request.Path=="/state/nagoya-jr-geometry"){int id=request.GetQueryInt("id",0);return RunOnGameThread(request,delegate{return NagoyaHattaShops.JrGeometry(id);});}
            if(request.Method=="GET"&&request.Path=="/state/nagoya-jr-passengers"){int id=request.GetQueryInt("lineId",0);return RunOnGameThread(request,delegate{return JrPassengerEvents.Status((ushort)id);});}
            if(request.Method=="GET"&&request.Path=="/state/station-geometry"){int id=request.GetQueryInt("id",0);return RunOnGameThread(request,delegate{return StationGeometryCommands.StationGeometry(id);});}
            if(request.Method=="GET"&&request.Path=="/state/station-prefab"){string name=request.GetQueryString("name","");return RunOnGameThread(request,delegate{return StationGeometryCommands.PrefabGeometry(name);});}
            if(request.Method=="POST"&&request.Path=="/commands/place-station"){string body=request.Body;return RunOnGameThread(request,delegate{return StationCommands.PlaceStation(body);});}
            if(request.Method=="POST"&&request.Path=="/commands/connect-station-track"){string body=request.Body;return RunOnGameThread(request,delegate{return StationCommands.ConnectTrack(body);});}

            if (request.Method == "GET" && request.Path == "/state/summary")
            {
                return RunOnGameThread(request, GameState.BuildSummaryJson);
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-import-terrain")
            {
                return RunOnGameThread(request, delegate { return NagoyaMapJob.ImportTerrain(request.Body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-register-facility-road")
                return RunOnGameThread(request, NagoyaCustomArterial.EnsureFacility);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-build-chita")
                return RunOnGameThread(request, delegate { return NagoyaChitaConnection.Build(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-complete-chita")
                return RunOnGameThread(request, delegate { return NagoyaChitaConnection.CompletePair(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-align-road-directions")
                return RunOnGameThread(request, delegate { return NagoyaRoadDirections.AlignSurveyedOneWays(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-refit-odaka-ramp")
                return RunNagoyaSimulationCommand(delegate { return NagoyaCustomArterial.RefitOdakaRamp(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-connect-odaka-arrival")
                return RunNagoyaSimulationCommand(delegate { return NagoyaOdakaArrival.Build(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-connect-odaka-departure")
                return RunNagoyaSimulationCommand(delegate { return NagoyaOdakaDeparture.Build(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-register-arterial")
                return RunOnGameThread(request, NagoyaCustomArterial.Ensure);
            if (request.Method == "GET" && request.Path == "/state/nagoya-custom-arterial")
                return RunOnGameThread(request, delegate { return NagoyaCustomArterial.Status(request.GetQueryString("name", NagoyaCustomArterial.PrefabName)); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-refit-arterial")
                return RunNagoyaSimulationCommand(delegate { return NagoyaCustomArterial.Refit(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-commission-utility-nodes")
                return RunNagoyaSimulationCommand(delegate { return NagoyaFunctionalCity.UtilityNodeTimestamps(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-native-service-grid")
                return RunNagoyaSimulationCommand(delegate { return NagoyaFunctionalCity.NativeServiceGrid(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-native-water-facility")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWaterFacility.Place(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-link-water-facility")
                return RunNagoyaSimulationCommand(delegate { return NagoyaWaterFacility.Link(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-functional-view")
                return RunOnGameThread(request, delegate { return NagoyaFunctionalCity.Presentation(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-name-metro")
                return RunNagoyaSimulationCommand(delegate { return NagoyaFunctionalCity.RenameMetro(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-functional-budget")
                return RunNagoyaSimulationCommand(delegate { return NagoyaFunctionalCity.CityBudget(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-functional-facilities")
                return RunNagoyaSimulationCommand(delegate { return NagoyaFunctionalCity.Inspect(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-check-building-frontages")
                return RunNagoyaSimulationCommand(delegate { return NagoyaBuildingFrontage.Check(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-review-startup-lots")
                return RunNagoyaSimulationCommand(delegate { return NagoyaStartupLotRepair.ReviewOrRestore(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-orient-building-frontages")
                return RunNagoyaSimulationCommand(delegate { return NagoyaBuildingFrontage.Orient(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-relocate-frontage-lot")
                return RunNagoyaSimulationCommand(delegate { return NagoyaZonedBuilding.RelocateFrontageLot(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-pave-frontage")
                return RunOnGameThread(request, delegate { return NagoyaFrontageWalk.Place(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-join-hatta-west")
                return RunNagoyaSimulationCommand(delegate { return NagoyaCustomArterial.JoinHattaWestApproach(JsonUtil.GetBool(request.Body, "dryRun", true)); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-probe-arterial-route")
                return RunNagoyaSimulationCommand(delegate { return NagoyaArterialRouteProbe.Start(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-probe-exact-road-route")
                return RunNagoyaSimulationCommand(delegate { return NagoyaArterialRouteProbe.StartExactRoads(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-refit-ground-trunk")
                return RunNagoyaSimulationCommand(delegate { return NagoyaCustomArterial.RefitGroundTrunk(request.Body); });
            if (request.Method == "GET" && request.Path == "/state/nagoya-arterial-route")
                return RunNagoyaSimulationCommand(NagoyaArterialRouteProbe.ReadAndRelease);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-apply-arterial-crossing")
                return RunNagoyaSimulationCommand(delegate { return NagoyaArterialCrossing.Apply(request.Body); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-build-batch")
            {
                return RunNagoyaSimulationCommand(delegate { return NagoyaMapJob.BuildBatch(request.Body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-zoned-building")
            {
                return RunNagoyaSimulationCommand(delegate { return NagoyaZonedBuilding.Place(request.Body); });
            }

            if (request.Method == "GET" && request.Path == "/state/nagoya-hatta-shops")
                return RunNagoyaSimulationCommand(NagoyaHattaShops.Status);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-hatta-shops")
                return RunNagoyaSimulationCommand(delegate { return NagoyaHattaShops.Place(JsonUtil.GetBool(request.Body, "dryRun", true)); });
            if (request.Method == "POST" && request.Path == "/commands/nagoya-sync-hatta-shops")
                return RunOnGameThread(request, NagoyaHattaShops.SyncVisuals);
            if(request.Method=="POST"&&request.Path=="/state/nagoya-civic-response")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCivicResponse.Read(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-police-budget")
                return RunNagoyaSimulationCommand(delegate { return NagoyaCivicResponse.PoliceBudget(request.Body); });

            if(request.Method=="POST"&&request.Path=="/commands/nagoya-hold-pickup-address")
                return RunNagoyaSimulationCommand(NagoyaCivicResponse.HoldPickupAddress);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-priority-response")
                return RunNagoyaSimulationCommand(delegate{return NagoyaCivicResponse.Dispatch(request.Body);});
            if(request.Method=="GET"&&request.Path=="/state/nagoya-civic-services")
                return RunNagoyaSimulationCommand(NagoyaHattaShops.CivicStatus);
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-civic-relocate-turbine")
                return RunNagoyaSimulationCommand(delegate{return NagoyaHattaShops.RelocateCivicTurbine(request.Body);});
            if(request.Method=="POST"&&request.Path=="/commands/nagoya-place-civic-services")
                return RunNagoyaSimulationCommand(delegate{return NagoyaHattaShops.PlaceCivic(request.Body);});
            if (request.Method == "GET" && request.Path == "/state/nagoya-plateau-landmark-geometry")
                return RunNagoyaSimulationCommand(NagoyaHattaShops.LandmarkGeometryStatus);
            if (request.Method == "GET" && request.Path == "/state/nagoya-district-buildings")
                return RunNagoyaSimulationCommand(NagoyaHattaShops.DistrictStatus);
            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-district-buildings")
                return RunNagoyaSimulationCommand(delegate { return NagoyaHattaShops.PlaceDistrict(request.Body); });

            if (request.Method == "POST" && request.Path == "/state/nagoya-terrain")
            {
                return RunOnGameThread(request, delegate {
                    return NagoyaMapJob.TerrainSample(JsonUtil.GetNumber(request.Body, "x", float.NaN),
                        JsonUtil.GetNumber(request.Body, "z", float.NaN));
                });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-prop")
            {
                return RunNagoyaSimulationCommand(delegate { return NagoyaMapJob.PlaceProp(request.Body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-tree")
            {
                return RunNagoyaSimulationCommand(delegate { return NagoyaMapJob.PlaceTree(request.Body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-visuals")
            {
                return RunOnGameThread(request, NagoyaRefinedVisuals.Apply);
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-place-verified-block")
            {
                string block = request.GetQueryString("block", "");
                if (!bridge.LevelLoaded || !NagoyaMapJob.CanEditNativeMap || !NagoyaMapJob.UseStationPrecinct)
                    return HttpResponse.Json(409, CommandResult.Fail("No verified Nagoya StationPrecinct map is loaded.").Json);
                // Controller.LoadDistrict creates Unity meshes/materials, so keep this
                // on the bridge's game-thread queue. Apply() rechecks the gate after
                // queuing in case the active map changes while the request waits.
                return RunOnGameThread(request, delegate { return NagoyaVerifiedBlocks.Apply(block); });
            }

            if (request.Method == "GET" && request.Path == "/state/nagoya-verified-blocks")
                return RunOnGameThread(request, NagoyaVerifiedBlocks.Status);

            if (request.Method == "GET" && request.Path == "/state/nagoya-unlimited-utilities")
                return RunOnGameThread(request, NagoyaUnlimitedUtilities.Status);

            if (request.Method == "GET" && request.Path == "/state/nagoya-housing-trace")
                return RunOnGameThread(request, NagoyaHousingTrace.Read);

            if (request.Method == "POST" && request.Path == "/commands/nagoya-unlimited-utilities")
            {
                string value = request.GetQueryString("enabled", "");
                if (value != "true" && value != "false")
                    return HttpResponse.Json(400, "{\"ok\":false,\"error\":\"Use enabled=true or enabled=false.\"}");
                return RunOnGameThread(request, delegate { return NagoyaUnlimitedUtilities.SetEnabled(value == "true"); });
            }

            if (request.Method == "GET" && request.Path == "/prefabs/nagoya-props")
            {
                return RunOnGameThread(request, delegate {
                    return NagoyaMapJob.PropPrefabs(request.GetQueryString("contains", ""));
                });
            }

            if (request.Method == "GET" && request.Path == "/state/nagoya-prop")
            {
                return RunOnGameThread(request, delegate { return NagoyaMapJob.ReadProp(request.GetQueryInt("id", 0)); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-capture")
            {
                return RunOnGameThread(request, delegate { return NagoyaMapJob.Capture(request.Body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/nagoya-save-map")
            {
                return RunOnGameThread(request, delegate { return NagoyaMapJob.Save(request.Body); });
            }

            if (request.Method == "GET" && request.Path == "/state/nagoya-metro-diagnostics")
            {
                return RunOnGameThread(request, NagoyaMetroDiagnostics.Build);
            }

            if (request.Method == "GET" && request.Path == "/state/problems")
            {
                int limit = request.GetQueryInt("limit", 200);
                return RunOnGameThread(request, delegate { return GameState.BuildProblemsJson(limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/demand")
            {
                return RunOnGameThread(request, GameState.BuildDemandJson);
            }

            if (request.Method == "GET" && request.Path == "/state/chirps")
            {
                int limit = request.GetQueryInt("limit", 50);
                return RunOnGameThread(request, delegate { return GameState.BuildChirpsJson(limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/zones")
            {
                return RunOnGameThread(request, GameState.BuildZonesJson);
            }

            if (request.Method == "GET" && request.Path == "/state/economy")
            {
                return RunOnGameThread(request, GameState.BuildEconomyJson);
            }

            if (request.Method == "GET" && request.Path == "/state/facilities")
            {
                int limit = request.GetQueryInt("limit", 500);
                string service = request.GetQueryString("service", "");
                bool includeMapObjects = request.GetQueryString("includeMapObjects", "false") == "true";
                return RunOnGameThread(request, delegate { return GameState.BuildFacilitiesJson(limit, service, includeMapObjects); });
            }

            if (request.Method == "GET" && request.Path == "/state/growables")
            {
                int limit = request.GetQueryInt("limit", 500);
                string service = request.GetQueryString("service", "");
                int afterId = request.GetQueryInt("afterId", 0);
                return RunOnGameThread(request, delegate { return GameState.BuildGrowablesJson(limit, service, afterId); });
            }

            if (request.Method == "GET" && request.Path == "/state/networks")
            {
                int limit = request.GetQueryInt("limit", 500);
                string service = request.GetQueryString("service", "");
                int afterId = request.GetQueryInt("afterId", 0);
                return RunOnGameThread(request, delegate { return GameState.BuildNetworksJson(limit, service, afterId); });
            }

            if (request.Method == "GET" && request.Path == "/state/network-segment-details")
            {
                ushort id = (ushort)request.GetQueryInt("id", 0);
                bool includeCurves = request.GetQueryString("includeCurves", "") == "true";
                return RunOnGameThread(request, delegate { return GameState.BuildNetworkSegmentDetailsJson(id, includeCurves); });
            }

            if (request.Method == "GET" && request.Path == "/state/network-node-details")
            {
                ushort id = (ushort)request.GetQueryInt("id", 0);
                return RunOnGameThread(request, delegate { return GameState.BuildNetworkNodeDetailsJson(id); });
            }

            if (request.Method == "GET" && request.Path == "/state/road-anomalies")
            {
                int limit = request.GetQueryInt("limit", 200);
                float nearMissDistance = request.GetQueryFloat("nearMissDistance", 16f);
                float shortSegmentLength = request.GetQueryFloat("shortSegmentLength", 28f);
                bool includeDeadEnds = request.GetQueryString("includeDeadEnds", "true") == "true";
                return RunOnGameThread(request, delegate { return GameState.BuildRoadAnomaliesJson(limit, nearMissDistance, shortSegmentLength, includeDeadEnds); });
            }

            if (request.Method == "GET" && request.Path == "/state/external-connections")
            {
                int limit = request.GetQueryInt("limit", 50);
                return RunOnGameThread(request, delegate { return GameState.BuildExternalConnectionsJson(limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/building-anomalies")
            {
                int limit = request.GetQueryInt("limit", 200);
                float roadClearance = request.GetQueryFloat("roadClearance", 0f);
                bool includeOriginal = request.GetQueryString("includeOriginal", "false") == "true";
                return RunOnGameThread(request, delegate { return GameState.BuildBuildingAnomaliesJson(limit, roadClearance, includeOriginal); });
            }

            if (request.Method == "GET" && request.Path == "/state/zone-anomalies")
            {
                int limit = request.GetQueryInt("limit", 200);
                int minMinorityCells = request.GetQueryInt("minMinorityCells", 3);
                int minUnzonedCells = request.GetQueryInt("minUnzonedCells", 6);
                bool includeUnzonedHoles = request.GetQueryString("includeUnzonedHoles", "true") == "true";
                return RunOnGameThread(request, delegate { return GameState.BuildZoneAnomaliesJson(limit, minMinorityCells, minUnzonedCells, includeUnzonedHoles); });
            }

            if (request.Method == "GET" && request.Path == "/state/saves")
            {
                return RunOnGameThread(request, SaveCommands.ListSaves);
            }

            if (request.Method == "GET" && request.Path == "/state/transport-lines")
            {
                int limit = request.GetQueryInt("limit", 256);
                return RunOnGameThread(request, delegate { return TransportCommands.BuildTransportLinesJson(limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/transport-vehicles")
            {
                int limit = request.GetQueryInt("limit", 256);
                ushort lineId = (ushort)request.GetQueryInt("lineId", 0);
                return RunOnGameThread(request, delegate { return TransportCommands.BuildTransportVehiclesJson(lineId, limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/transport-line-anomalies")
            {
                int limit = request.GetQueryInt("limit", 256);
                return RunOnGameThread(request, delegate { return TransportCommands.BuildTransportLineAnomaliesJson(limit); });
            }

            if (request.Method == "GET" && request.Path == "/state/transport-station-anomalies")
            {
                int limit = request.GetQueryInt("limit", 256);
                float maxStopDistance = request.GetQueryFloat("maxStopDistance", 96f);
                return RunOnGameThread(request, delegate { return TransportCommands.BuildTransportStationAnomaliesJson(limit, maxStopDistance); });
            }

            if (request.Method == "GET" && request.Path == "/state/transport-line-paths")
            {
                ushort lineId = (ushort)request.GetQueryInt("lineId", 0);
                return RunOnGameThread(request, delegate { return TransportCommands.BuildTransportLinePathDetailsJson(lineId); });
            }

            if (request.Method == "GET" && request.Path == "/state/map-areas")
            {
                return RunOnGameThread(request, AreaCommands.BuildMapAreasJson);
            }

            if (request.Method == "GET" && request.Path == "/state/game-settings")
            {
                return RunOnGameThread(request, SettingsCommands.BuildGameSettingsJson);
            }

            if (request.Method == "GET" && request.Path == "/prefabs/roads")
            {
                return RunOnGameThread(request, GameState.BuildRoadPrefabsJson);
            }

            if (request.Method == "GET" && request.Path == "/prefabs/networks")
            {
                string service = request.GetQueryString("service", "");
                return RunOnGameThread(request, delegate { return GameState.BuildNetworkPrefabsJson(service); });
            }

            if (request.Method == "GET" && request.Path == "/prefabs/buildings")
            {
                string service = request.GetQueryString("service", "");
                return RunOnGameThread(request, delegate { return GameState.BuildBuildingPrefabsJson(service); });
            }

            if (request.Method == "POST" && request.Path == "/commands/build-road")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return RoadCommands.BuildRoad(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/build-metro-network")
            {
                // Unlike the legacy build-road/build-network routes, this
                // endpoint schedules RoadCommands.BuildRoad directly on the
                // simulation thread and waits on the HTTP thread only.
                CommandResult result = MetroNetworkCommands.BuildMetroNetwork(request.Body);
                return HttpResponse.Json(result.Ok ? 200 : 500, result.Json);
            }

            if (request.Method == "POST" && request.Path == "/commands/build-utility-network")
            {
                CommandResult result = UtilityNetworkCommands.BuildUtilityNetwork(request.Body);
                return HttpResponse.Json(result.Ok ? 200 : 500, result.Json);
            }

            if (request.Method == "POST" && request.Path == "/commands/build-network")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return RoadCommands.BuildRoad(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/set-zone")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return ZoneCommands.SetZone(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/repair-zones-to-growables")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return ZoneCommands.RepairZonesToGrowables(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/repair-zone-clusters")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return ZoneCommands.RepairZoneClusters(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/place-building")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return BuildingCommands.PlaceBuilding(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/move-building")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return BuildingCommands.MoveBuilding(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/set-building-active")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return BuildingCommands.SetBuildingActive(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/disable-blocked-assets")
            {
                return RunOnGameThread(request, AssetCommands.DisableBlockedAssets);
            }

            if (request.Method == "POST" && request.Path == "/commands/set-simulation-speed")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return SimulationCommands.SetSimulationSpeed(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/set-tax-rate")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return EconomyCommands.SetTaxRate(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/bulldoze")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return BulldozeCommands.Bulldoze(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/save")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return SaveCommands.Save(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/create-transport-line")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return TransportCommands.CreateTransportLine(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/release-transport-line")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return TransportCommands.ReleaseTransportLine(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/assign-transport-line-depot")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return TransportCommands.AssignTransportLineDepot(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/refresh-transport-network")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return TransportCommands.RefreshTransportNetwork(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/unlock-map-areas")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return AreaCommands.UnlockMapAreas(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/set-autosave")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return SettingsCommands.SetAutoSave(body); });
            }

            if (request.Method == "POST" && request.Path == "/commands/batch")
            {
                string body = request.Body;
                return RunOnGameThread(request, delegate { return BatchCommands.Execute(body); });
            }

            return HttpResponse.Json(404, "{\"ok\":false,\"error\":\"Not found\"}");
        }

        private HttpResponse RunOnGameThread(HttpRequest request, Func<CommandResult> action)
        {
            if (!bridge.LevelLoaded)
            {
                return HttpResponse.Json(409, "{\"ok\":false,\"error\":\"No city is loaded.\"}");
            }

            CommandResult result = bridge.Queue.RunSync(action, 10000);
            bridge.Queue.RunSync(delegate
            {
                AgentBridgeNotifier.Notify((result.Ok ? "API OK: " : "API FAIL: ") + DescribeRequest(request));
                return CommandResult.FromJson("{\"ok\":true}");
            }, 10000);
            return HttpResponse.Json(result.Ok ? 200 : 500, result.Json);
        }

        private HttpResponse RunNagoyaSimulationCommand(Func<CommandResult> action)
        {
            if (!bridge.LevelLoaded || !NagoyaMapJob.CanEditNativeMap)
                return HttpResponse.Json(409, CommandResult.Fail("No verified Nagoya terrain is loaded.").Json);
            var gate = new object();
            CommandResult result = null;
            bool cancelled = false;
            SimulationManager.instance.AddAction(delegate {
                lock (gate)
                {
                    if (cancelled)
                        return;
                    try
                    {
                        result = NagoyaMapJob.CanEditNativeMap ? action()
                            : CommandResult.Fail("The active map changed.");
                    }
                    catch (Exception error)
                    {
                        result = CommandResult.Fail(error.GetBaseException().Message);
                    }
                    System.Threading.Monitor.Pulse(gate);
                }
            });
            lock (gate)
            {
                if (result == null)
                    System.Threading.Monitor.Wait(gate, 8000);
                if (result == null)
                {
                    cancelled = true;
                    return HttpResponse.Json(503, CommandResult.Fail("Native simulation request was not started.").Json);
                }
                return HttpResponse.Json(result.Ok ? 200 : 500, result.Json);
            }
        }

        private static string DescribeRequest(HttpRequest request)
        {
            string body = request.Body == null ? "" : request.Body;

            if (request.Method == "GET")
            {
                if (request.Path == "/state/summary") return "Read city summary";
                if (request.Path == "/state/problems") return "Read city problems";
                if (request.Path == "/state/demand") return "Read zone demand";
                if (request.Path == "/state/chirps") return "Read citizen chirps";
                if (request.Path == "/state/zones") return "Read zoning summary";
                if (request.Path == "/state/economy") return "Read economy state";
                if (request.Path == "/state/facilities") return "Read facilities";
                if (request.Path == "/state/growables") return "Read growable buildings";
                if (request.Path == "/state/networks") return "Read networks";
                if (request.Path == "/state/network-segment-details") return "Read network segment details";
                if (request.Path == "/state/network-node-details") return "Read network node details";
                if (request.Path == "/state/road-anomalies") return "Inspect road anomalies";
                if (request.Path == "/state/external-connections") return "Inspect external connections";
                if (request.Path == "/state/building-anomalies") return "Inspect building placement";
                if (request.Path == "/state/zone-anomalies") return "Inspect zoning anomalies";
                if (request.Path == "/state/saves") return "List saves";
                if (request.Path == "/state/transport-lines") return "Read transport lines";
                if (request.Path == "/state/transport-vehicles") return "Read transport vehicles";
                if (request.Path == "/state/transport-line-anomalies") return "Inspect transport line anomalies";
                if (request.Path == "/state/transport-station-anomalies") return "Inspect transport station anomalies";
                if (request.Path == "/state/transport-line-paths") return "Inspect transport line paths";
                if (request.Path == "/prefabs/roads") return "List road prefabs";
                if (request.Path == "/prefabs/networks") return "List network prefabs";
                if (request.Path == "/prefabs/buildings") return "List building prefabs";
                return "GET " + request.Path;
            }

            if (request.Path == "/commands/build-network" || request.Path == "/commands/build-road")
            {
                string prefab = JsonUtil.GetString(body, "roadPrefab", "network");
                return "Build network " + prefab;
            }

            if (request.Path == "/commands/set-zone")
            {
                return "Set zone " + JsonUtil.GetString(body, "zone", "");
            }

            if (request.Path == "/commands/repair-zones-to-growables")
            {
                return "Repair zones to growables";
            }

            if (request.Path == "/commands/repair-zone-clusters")
            {
                return "Repair zone clusters";
            }

            if (request.Path == "/commands/place-building")
            {
                return "Place building " + JsonUtil.GetString(body, "buildingPrefab", "");
            }

            if (request.Path == "/commands/move-building")
            {
                return "Move building #" + ((int)JsonUtil.GetNumber(body, "id", 0f)).ToString();
            }

            if (request.Path == "/commands/set-building-active")
            {
                return "Set building active #" + ((int)JsonUtil.GetNumber(body, "id", 0f)).ToString();
            }

            if (request.Path == "/commands/disable-blocked-assets")
            {
                return "Disable blocked assets";
            }

            if (request.Path == "/commands/bulldoze")
            {
                string entityType = JsonUtil.GetString(body, "entityType", "entity");
                return "Bulldoze " + entityType + " #" + ((int)JsonUtil.GetNumber(body, "id", 0f)).ToString();
            }

            if (request.Path == "/commands/save")
            {
                return "Save city " + JsonUtil.GetString(body, "name", "AgentAutoSave");
            }

            if (request.Path == "/commands/create-transport-line")
            {
                return "Create transport line " + JsonUtil.GetString(body, "transportType", "Bus");
            }

            if (request.Path == "/commands/release-transport-line")
            {
                return "Release transport line #" + ((int)JsonUtil.GetNumber(body, "id", 0f)).ToString();
            }

            if (request.Path == "/commands/assign-transport-line-depot")
            {
                return "Assign depot to transport line #" + ((int)JsonUtil.GetNumber(body, "id", 0f)).ToString();
            }

            if (request.Path == "/commands/refresh-transport-network")
            {
                return "Refresh transport network " + JsonUtil.GetString(body, "transportType", "Metro");
            }

            if (request.Path == "/commands/set-simulation-speed")
            {
                if (JsonUtil.GetBool(body, "paused", false))
                {
                    return "Pause simulation";
                }
                return "Set simulation speed " + ((int)JsonUtil.GetNumber(body, "speed", 0f)).ToString();
            }

            if (request.Path == "/commands/set-tax-rate")
            {
                return "Set tax rate " + ((int)JsonUtil.GetNumber(body, "rate", 0f)).ToString();
            }

            if (request.Path == "/commands/batch")
            {
                return "Run batch commands";
            }

            return request.Method + " " + request.Path;
        }

        private sealed class HttpRequest
        {
            public string Method;
            public string Path;
            public string Query;
            public string Body;

            public int GetQueryInt(string name, int defaultValue)
            {
                if (Query == null || Query.Length == 0)
                {
                    return defaultValue;
                }

                string[] pairs = Query.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    string[] parts = pairs[i].Split('=');
                    if (parts.Length == 2 && parts[0] == name)
                    {
                        int value;
                        if (int.TryParse(parts[1], out value))
                        {
                            return value;
                        }
                    }
                }

                return defaultValue;
            }

            public float GetQueryFloat(string name, float defaultValue)
            {
                if (Query == null || Query.Length == 0)
                {
                    return defaultValue;
                }

                string[] pairs = Query.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    string[] parts = pairs[i].Split('=');
                    if (parts.Length == 2 && parts[0] == name)
                    {
                        float value;
                        if (float.TryParse(parts[1], out value))
                        {
                            return value;
                        }
                    }
                }

                return defaultValue;
            }

            public string GetQueryString(string name, string defaultValue)
            {
                if (Query == null || Query.Length == 0)
                {
                    return defaultValue;
                }

                string[] pairs = Query.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    string[] parts = pairs[i].Split('=');
                    if (parts.Length == 2 && parts[0] == name)
                    {
                        return Uri.UnescapeDataString(parts[1].Replace("+", " "));
                    }
                }

                return defaultValue;
            }

            public static HttpRequest Read(NetworkStream stream)
            {
                MemoryStream headerBytes = new MemoryStream();
                int matched = 0;

                while (true)
                {
                    int b = stream.ReadByte();
                    if (b < 0)
                    {
                        break;
                    }

                    headerBytes.WriteByte((byte)b);

                    if ((matched == 0 && b == '\r') ||
                        (matched == 1 && b == '\n') ||
                        (matched == 2 && b == '\r') ||
                        (matched == 3 && b == '\n'))
                    {
                        matched++;
                        if (matched == 4)
                        {
                            break;
                        }
                    }
                    else
                    {
                        matched = b == '\r' ? 1 : 0;
                    }

                    if (headerBytes.Length > 65536)
                    {
                        throw new InvalidOperationException("Request headers are too large.");
                    }
                }

                string headers = Encoding.UTF8.GetString(headerBytes.ToArray());
                string[] lines = headers.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                string[] first = lines[0].Split(' ');
                int contentLength = 0;

                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int colon = line.IndexOf(':');
                    if (colon > 0 && string.Compare(line.Substring(0, colon), "Content-Length", true) == 0)
                    {
                        int.TryParse(line.Substring(colon + 1).Trim(), out contentLength);
                    }
                }

                byte[] bodyBytes = new byte[contentLength];
                int offset = 0;
                while (offset < contentLength)
                {
                    int read = stream.Read(bodyBytes, offset, contentLength - offset);
                    if (read <= 0)
                    {
                        break;
                    }
                    offset += read;
                }

                HttpRequest request = new HttpRequest();
                request.Method = first.Length > 0 ? first[0].ToUpperInvariant() : "";
                string target = first.Length > 1 ? first[1] : "/";
                int queryIndex = target.IndexOf('?');
                if (queryIndex >= 0)
                {
                    request.Path = target.Substring(0, queryIndex);
                    request.Query = target.Substring(queryIndex + 1);
                }
                else
                {
                    request.Path = target;
                    request.Query = "";
                }
                request.Body = Encoding.UTF8.GetString(bodyBytes, 0, offset);
                return request;
            }
        }

        private sealed class HttpResponse
        {
            private readonly int status;
            private readonly string body;

            private HttpResponse(int status, string body)
            {
                this.status = status;
                this.body = body;
            }

            public static HttpResponse Json(int status, string body)
            {
                return new HttpResponse(status, body);
            }

            public void Write(NetworkStream stream)
            {
                byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                string header = "HTTP/1.1 " + status + " " + Reason(status) + "\r\n" +
                    "Content-Type: application/json; charset=utf-8\r\n" +
                    "Content-Length: " + bodyBytes.Length + "\r\n" +
                    "Access-Control-Allow-Origin: *\r\n" +
                    "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                    "Access-Control-Allow-Headers: Content-Type\r\n" +
                    "Connection: close\r\n\r\n";

                byte[] headerBytes = Encoding.ASCII.GetBytes(header);
                stream.Write(headerBytes, 0, headerBytes.Length);
                stream.Write(bodyBytes, 0, bodyBytes.Length);
            }

            private static string Reason(int status)
            {
                if (status == 200) return "OK";
                if (status == 404) return "Not Found";
                if (status == 409) return "Conflict";
                return "Internal Server Error";
            }
        }
    }
}

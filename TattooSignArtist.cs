using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Threading;
using System.IO.Compression;
using Stopwatch = System.Diagnostics.Stopwatch;
using UnityEngine;
using Oxide.Game.Rust.Cui;
using System.Globalization;
using UnityEngine.Networking;

namespace Oxide.Plugins
{
    [Info("TattooSignArtist", "Snus", "0.10.11")]
    [Description("Native Rust tattoo importer with indexed visual placement, incremental CUI, worker PNG encoding and undo/redo.")]
    public class TattooSignArtist : RustPlugin
    {
        private const string Perm = "tattoosignartist.use";
        private const string NativePerm = "tattoosignartist.native.use";
        private const string AdminPerm = "tattoosignartist.admin";
        private const ulong HeadPart = 64UL, BodyPart = 65UL;
        private static readonly byte[] Empty = new byte[0];
        private static readonly uint[] CrcTable = BuildCrcTable();
        private readonly Dictionary<ulong, Job> jobs = new Dictionary<ulong, Job>();
        private readonly Dictionary<ulong, float> cooldown = new Dictionary<ulong, float>();
        private readonly HashSet<string> allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Settings settings;
        private bool stopping;

        private sealed class Job
        {
            public Coroutine Routine;
            public UnityWebRequest Request;
            public BoundedDownload Handler;
            public volatile bool Cancelled;
            public string ResizeMode;
            public Color32 Background;
            public Editor Editor;
            public bool Admin;
            public BasePlayer Actor;
            public uint BaseHead, BaseBody;
        }

        private sealed class BoundedDownload : DownloadHandlerScript
        {
            private readonly MemoryStream buffer;
            private readonly int limit;
            public bool TooLarge { get; private set; }

            public BoundedDownload(int max) : base(new byte[32768])
            {
                limit = max;
                buffer = new MemoryStream(Math.Min(max, 65536));
            }

            protected override bool ReceiveData(byte[] data, int length)
            {
                if (length == 0) return true;
                if (data == null || length < 0 || length > data.Length) return false;
                if (length > limit - buffer.Length) { TooLarge = true; return false; }
                int needed = (int)buffer.Length + length;
                if (needed > buffer.Capacity)
                    buffer.Capacity = Math.Min(limit, Math.Max(needed, buffer.Capacity * 2));
                buffer.Write(data, 0, length);
                return true;
            }

            public byte[] ReadBytes() { return buffer.ToArray(); }
            public void ReleaseBuffer() { buffer.Dispose(); }
        }

        private sealed class ChatSettings
        {
            public bool Enabled = true;
            public string Prefix = "[TattooSignArtist]";
            public string PrefixColor = "#DB8458";
            public string MessageColor = "#FFFFFF";
            public string IconSteamID = "76561198591419444";
        }

        private class Settings
        {
            // False: Rust admins have a personal-use exemption. True: everyone needs use permission.
            public bool RequirePermissionForAdmins = false;
            public ChatSettings Chat = new ChatSettings();
            public int MaxDownloadBytes = 12582912;
            public int MaxImageDimension = 4096;
            public int TimeoutSeconds = 25;
            public int CooldownSeconds = 10;
            public int MaxConcurrentImports = 2;
            public bool RequireNativeDimensions = false; // Legacy; output is always native size.
            public bool AllowAllHttpsHosts = true;
            public int MaxRedirects = 5;
            public bool AutoResizeImages = true;
            public bool PreserveAspectRatio = true;
            public bool PadTransparentBackground = true;
            public bool AllowJpegInput = true;
            // Null values migrate older configuration without changing existing preferences.
            public string ResizeMode = null;
            public string BackgroundColor = null;
            public int MaxSourcePixels = 16777216;
            public string PerformanceProfile = "balanced";
            // Zero uses the selected profile. Existing download limits are preserved.
            public int PreviewDebounceMs = 0;
            public int MaxRenderWorkers = 0;
            public int ModelCacheMiB = 0;
            public int UndoHistory = 0;
            public bool EnableDragPlacement = true;
            public bool EnableAppliedLayerEditing = true;
            public bool EnableDirectLayerSelection = true;
            public int MaxOpenEditors = 8;
            public int EditorIdleMinutes = 20;
            public int MaxDraftLayers = 4;
            public int MaxEditorSourceMiB = 24;
            public int MaxModerationBackups = 5;
            public bool ConfirmModerationActions = true;
            // Opt-in until native sessions have been verified on the running Rust build.
            public bool EnableNative3D = false;
            public bool PreloadVisualMaps = true;
            // Global cap: at most one picker batch per Unity frame, across all editors.
            public int PickerButtonsPerFrame = 48;
            public bool EnableTattooLibrary = true;
            public bool LibraryAutoSave = true;
            public bool LibraryRestoreOnRespawn = false;
            public int MaxLibraryDesigns = 12;
            public int MaxLibraryVersions = 5;
            public int MaxLibraryMiB = 32;
            public int LibraryPreviewCacheMiB = 8;
            // High population: admission limits, not a hard process-memory cap.
            public int MaxNativeSessions = 24;
            public int MaxOpenLibraries = 48;
            public int MaxLibraryPreviews = 4;
            public int MaxPendingLibraryOperations = 32;
            public int LibraryQueueTimeoutSeconds = 60;
            public int MainThreadPumpBudgetMs = 4;
            public bool EnableManagedPreviewPng = true;
            public bool EnableTexturedMannequin = true;
            public bool EnableExperimentalOrbit = true;
            // Existing installs may opt out; saved view keys remain compatible.
            public bool DefaultOrbitView = true;
            public bool EnablePreviewCensorship = true;
            public bool DefaultPreviewCensorship = true;
            public bool AutoSelectMannequinGender = true;
            public int SessionReservationMiB = 1024;
            public Dictionary<string, Region> Regions = new Dictionary<string, Region>();
            public List<string> AllowedHosts = new List<string> { "i.imgur.com", "cdn.discordapp.com", "media.discordapp.net", "raw.githubusercontent.com" };
        }

        private ulong chatIconId;
        private string chatPrefix, chatMessageOpen;

        private static string ValidChatColor(string value,string fallback)
        {
            if(value==null)return fallback;
            value=value.Trim();
            if(value.Length!=7||value[0]!='#')return fallback;
            for(int i=1;i<value.Length;i++)if(!Uri.IsHexDigit(value[i]))return fallback;
            return value.ToUpperInvariant();
        }
        private void ConfigureChat()
        {
            if(settings.Chat==null)settings.Chat=new ChatSettings();
            var c=settings.Chat;
            string prefix=(c.Prefix??"[TattooSignArtist]").Replace("<","").Replace(">","").Replace("\r"," ").Replace("\n"," ").Trim();
            if(prefix.Length>64)prefix=prefix.Substring(0,64);
            c.Prefix=prefix;
            c.PrefixColor=ValidChatColor(c.PrefixColor,"#DB8458");
            c.MessageColor=ValidChatColor(c.MessageColor,"#FFFFFF");
            ulong id;
            const ulong steamBase=76561197960265728UL;
            if(!ulong.TryParse(c.IconSteamID,NumberStyles.None,CultureInfo.InvariantCulture,out id)||
                (id!=0&&(id<=steamBase||id>steamBase+uint.MaxValue)))id=0;
            chatIconId=id;
            c.IconSteamID=id.ToString(CultureInfo.InvariantCulture);
            chatPrefix=prefix.Length==0?null:"<color="+c.PrefixColor+">"+prefix+"</color>";
            chatMessageOpen="<color="+c.MessageColor+">";
        }
        private void ChatReply(BasePlayer player,string message)
        {
            if(player==null||!player.IsConnected||string.IsNullOrEmpty(message))return;
            if(settings==null||settings.Chat==null||!settings.Chat.Enabled)
            {
                SendReply(player,message);
                return;
            }
            // Use the Oxide player library to preserve native chat and OnMessagePlayer hooks.
            Player.Reply(player,chatMessageOpen+message+"</color>",chatPrefix,chatIconId);
        }

        protected override void LoadDefaultConfig() { Config.WriteObject(new Settings(), true); }

        private void Init()
        {
            bool valid = true;
            try { settings = Config.ReadObject<Settings>() ?? new Settings(); }
            catch (Exception ex)
            {
                valid = false;
                settings = new Settings { RequirePermissionForAdmins = true };
                PrintError("Invalid config: " + ex.Message);
            }

            ConfigureChat();
            settings.MaxDownloadBytes = Math.Max(1024, Math.Min(settings.MaxDownloadBytes, 16777216));
            settings.MaxImageDimension = Math.Max(64, Math.Min(settings.MaxImageDimension, 8192));
            settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
            settings.CooldownSeconds = Math.Max(1, Math.Min(settings.CooldownSeconds, 3600));
            settings.MaxConcurrentImports = Math.Max(1, Math.Min(settings.MaxConcurrentImports, 4));
            settings.MaxRedirects = Math.Max(0, Math.Min(settings.MaxRedirects, 10));
            settings.MaxSourcePixels = Math.Max(262144, Math.Min(settings.MaxSourcePixels, 16777216));
            string mode;
            if (!TryMode(settings.ResizeMode, out mode))
                mode = settings.PreserveAspectRatio ? "fit" : "stretch";
            settings.ResizeMode = mode;
            Color32 background;
            if (!TryBackground(settings.BackgroundColor, out background))
                settings.BackgroundColor = settings.PadTransparentBackground ? "transparent" : "#000000";

            if (settings.AllowedHosts != null)
                foreach (string host in settings.AllowedHosts)
                    if (!string.IsNullOrWhiteSpace(host)) allowedHosts.Add(host.Trim());

            settings.MaxOpenEditors = Math.Max(1,Math.Min(20,settings.MaxOpenEditors));
            settings.EditorIdleMinutes = Math.Max(5,Math.Min(60,settings.EditorIdleMinutes));
            settings.MaxDraftLayers = Math.Max(1,Math.Min(6,settings.MaxDraftLayers));
            settings.MaxEditorSourceMiB = Math.Max(16,Math.Min(64,settings.MaxEditorSourceMiB));
            settings.MaxModerationBackups = Math.Max(1,Math.Min(20,settings.MaxModerationBackups));
            settings.PickerButtonsPerFrame = Math.Max(16,Math.Min(96,settings.PickerButtonsPerFrame));
            settings.MaxLibraryDesigns=Math.Max(1,Math.Min(50,settings.MaxLibraryDesigns));
            settings.MaxLibraryVersions=Math.Max(1,Math.Min(20,settings.MaxLibraryVersions));
            settings.MaxLibraryMiB=Math.Max(10,Math.Min(64,settings.MaxLibraryMiB));
            settings.LibraryPreviewCacheMiB=Math.Max(0,Math.Min(32,settings.LibraryPreviewCacheMiB));
            settings.MaxNativeSessions=Math.Max(1,Math.Min(128,settings.MaxNativeSessions));
            settings.MaxOpenLibraries=Math.Max(1,Math.Min(256,settings.MaxOpenLibraries));
            settings.MaxLibraryPreviews=Math.Max(1,Math.Min(16,settings.MaxLibraryPreviews));
            settings.MaxPendingLibraryOperations=Math.Max(1,Math.Min(128,settings.MaxPendingLibraryOperations));
            settings.LibraryQueueTimeoutSeconds=Math.Max(10,Math.Min(180,settings.LibraryQueueTimeoutSeconds));
            settings.MainThreadPumpBudgetMs=Math.Max(1,Math.Min(20,settings.MainThreadPumpBudgetMs));
            settings.SessionReservationMiB=Math.Max(128,Math.Min(4096,settings.SessionReservationMiB));
            // The compact distribution has one orbit model per gender. Old config keys are retained for migration.
            settings.EnableExperimentalOrbit=true;settings.DefaultOrbitView=true;
            ConfigurePerformance();
            permission.RegisterPermission(LibraryPerm, this);
            permission.RegisterPermission(Perm, this);
            permission.RegisterPermission(NativePerm, this);
            permission.RegisterPermission(AdminPerm, this);
            InitModeration();InitLibrary();
            if (valid) Config.WriteObject(settings, true);
            InitializeWorkPumps();
            visualMapFolder=Path.Combine(Oxide.Core.Interface.Oxide.DataDirectory,"TattooSignArtist");
            if(settings.PreloadVisualMaps)QueueAllVisualMaps();
        }


        // Demand-driven main-thread pumps. All state producers and callbacks run on
        // the server thread; workers only complete tasks or update atomic counters.
        // A pump is armed at the transition that creates work, including cache hits.
        // Each running timer keeps its original cadence and stops once work drains.
        private sealed class WorkPump
        {
            public string Name;
            public float Interval;
            public Func<bool> Needed;
            public Action Poll, Cleanup, Callback;
            public Oxide.Plugins.Timer Handle;
            public long Calls, EmptyCalls, Starts, Stops, Ticks, MaxTicks, Failures;
            public float NextErrorLog;
            public readonly long[] Latency=new long[7];
        }
        private WorkPump mapPump,basePump,pickerPump,applyPump,nativePump,libraryPreviewPump,ioPump,editorPrunePump,libraryPrunePump,cooldownPump;
        private WorkPump[] workPumps;
        private long pumpStartedAt;
        private readonly List<WorkPump> budgetWait=new List<WorkPump>();
        private int budgetFrame=-1,mapCursor,baseCursor,applyCursor,inspectCursor;
        private long budgetSpent,budgetMaxFrame,budgetDeferred,budgetOverruns;
        private int peakEditors,peakNative,peakLibraries,peakInspections,peakLibraryQueue;
        private long admissionRejected,libraryQueuedStarts,libraryQueueExpired,libraryQueueWaitMax;
        private readonly long[] libraryWaitBuckets=new long[5];
        private readonly HashSet<LibraryUi> activeLibraryPreviews=new HashSet<LibraryUi>();
        // An intentionally conservative session reservation, not actual retained RAM.
        // Shared caches, native allocations, imports and worker-only objects are additional.
        private long SessionReservation(int editorCount,int previewCount)
        {
            return (long)editorCount*(settings.MaxEditorSourceMiB+24+historyBudget/1048576+(settings.EnableAppliedLayerEditing?9:0))
                 +(long)previewCount*16+(long)workerLimit*(settings.MaxLibraryMiB+24)+RetainedOrbitMapMiB();
        }
        private long RetainedOrbitMapMiB()
        {
            // Orbit assets are loaded on demand. Count additional retained editor
            // maps once rather than reducing the capacity of legacy-only sessions.
            var maps=new HashSet<VisualMap>();long bytes=0;
            foreach(var e in editors.Values)
            {
                if(e.Visual!=null&&e.Visual.SampleXY!=null&&maps.Add(e.Visual))bytes+=e.Visual.Bytes;
                foreach(var layer in e.Layers)if(layer.Map!=null&&layer.Map.SampleXY!=null&&maps.Add(layer.Map))bytes+=layer.Map.Bytes;
                if(e.Applied!=null)foreach(var layer in e.Applied.Layers)if(layer.Map!=null&&layer.Map.SampleXY!=null&&maps.Add(layer.Map))bytes+=layer.Map.Bytes;
            }
            return (bytes+1048575)/1048576;
        }
        private bool ReserveSessions(int editorCount,int previewCount)
        {
            if(SessionReservation(editorCount,previewCount)<=settings.SessionReservationMiB)return true;
            admissionRejected++;return false;
        }
        private void RecordCapacity()
        {
            peakEditors=Math.Max(peakEditors,editors.Count);
            peakNative=Math.Max(peakNative,nativeSessions.Count);
            peakLibraries=Math.Max(peakLibraries,libraryUis.Count);
            peakInspections=Math.Max(peakInspections,activeLibraryPreviews.Count);
            peakLibraryQueue=Math.Max(peakLibraryQueue,libraryIo.Count);
        }
        private static List<T> FairSnapshot<T>(List<T> buffer,ICollection<T> values,ref int cursor)
        {
            Snapshot(buffer,values);
            if(buffer.Count==0){cursor=0;return buffer;}
            int offset=cursor%buffer.Count;cursor=(offset+1)%buffer.Count;
            if(offset>0){buffer.Reverse(0,offset);buffer.Reverse(offset,buffer.Count-offset);buffer.Reverse();}
            return buffer;
        }
        private bool BudgetedPump(WorkPump pump)
        {return pump==mapPump||pump==basePump||pump==pickerPump||pump==applyPump||pump==libraryPreviewPump||pump==ioPump;}
        private long PumpBudgetTicks(){return Math.Max(1L,(long)settings.MainThreadPumpBudgetMs*Stopwatch.Frequency/1000L);}
        private void RefreshBudgetFrame()
        {
            if(budgetFrame==Time.frameCount)return;
            budgetFrame=Time.frameCount;budgetSpent=0;
        }
        private bool AdmitPump(WorkPump pump)
        {
            RefreshBudgetFrame();
            // FIFO tickets prevent a busy picker or map pump from always winning.
            for(int i=budgetWait.Count-1;i>=0;i--)
                if(budgetWait[i].Handle==null||!budgetWait[i].Needed()||
                   (budgetWait[i]==libraryPreviewPump&&!NeedLibraryPreviewWork()))budgetWait.RemoveAt(i);
            if(!budgetWait.Contains(pump))budgetWait.Add(pump);
            if(budgetWait[0]!=pump||budgetSpent>=PumpBudgetTicks()){budgetDeferred++;return false;}
            budgetWait.RemoveAt(0);return true;
        }
        private void ChargePump(long ticks)
        {
            budgetSpent+=ticks;budgetMaxFrame=Math.Max(budgetMaxFrame,budgetSpent);
            if(budgetSpent>PumpBudgetTicks())budgetOverruns++;
        }
        private readonly List<Editor> mapScratch=new List<Editor>(),baseScratch=new List<Editor>(),applyScratch=new List<Editor>(),editorPruneScratch=new List<Editor>();
        private readonly List<NativeSession> nativeScratch=new List<NativeSession>();
        private readonly List<ModerationUi> modPruneScratch=new List<ModerationUi>();
        private readonly List<LibraryUi> previewScratch=new List<LibraryUi>(),libraryPruneScratch=new List<LibraryUi>();
        private readonly List<LibraryIo> ioScratch=new List<LibraryIo>();
        private readonly List<KeyValuePair<ulong,float>> cooldownScratch=new List<KeyValuePair<ulong,float>>(),libraryCooldownScratch=new List<KeyValuePair<ulong,float>>();
        private static List<T> Snapshot<T>(List<T> buffer,ICollection<T> values)
        {
            buffer.Clear();buffer.AddRange(values);return buffer;
        }
        private WorkPump NewPump(string name,float interval,Func<bool> needed,Action poll,Action cleanup=null)
        {
            var pump=new WorkPump{Name=name,Interval=interval,Needed=needed,Poll=poll,Cleanup=cleanup};
            pump.Callback=()=>TickPump(pump);return pump;
        }
        private bool NeedMaps()
        {
            if(loadingMap!=null||mapQueue.Count!=0)return true;
            foreach(var e in editors.Values)if(e.PendingViewKey!=null)return true;
            return false;
        }
        private bool NeedBasePreviews()
        {
            foreach(var e in editors.Values)if(e.BasePreview!=null||e.BasePreviewWanted)return true;
            return false;
        }
        private bool NeedQueuedApplies()
        {
            foreach(var e in editors.Values)if(e.ApplyQueued)return true;
            return false;
        }
        private bool NeedLibraryPreviews()
        {
            return activeLibraryPreviews.Count!=0;
        }
        private bool NeedLibraryPreviewWork()
        {
            foreach(var ui in activeLibraryPreviews)
            {
                var v=ui.Preview;if(v!=null&&!v.Failed&&v.Crc==0)return true;
            }
            return false;
        }
        // Authorization checks remain at the original 100 ms cadence, regardless
        // of the work budget. Completed previews do not enter the heavy work queue.
        private void CheckLibraryPreviewSafety()
        {
            foreach(var ui in Snapshot(previewScratch,activeLibraryPreviews))
            {
                var v=ui.Preview;
                if(v==null){activeLibraryPreviews.Remove(ui);continue;}
                if(ui.Actor==null){CloseLibraryPreview(ui);continue;}
                if(!LibraryPreviewAllowed(ui)){CloseLibrary(ui.Actor);continue;}
                if(v.Stale){CloseLibraryPreview(ui);ui.Message="Saved library changed. Select a version again.";DrawLibrary(ui);}
            }
        }
        private void InitializeWorkPumps()
        {
            pumpStartedAt=Stopwatch.GetTimestamp();
            mapPump=NewPump("maps",.10f,NeedMaps,PollVisualMaps,mapScratch.Clear);
            basePump=NewPump("base",.10f,NeedBasePreviews,PollBasePreviews,baseScratch.Clear);
            pickerPump=NewPump("picker",.02f,()=>pickerQueue.Count!=0,PollPickerUi);
            applyPump=NewPump("apply",.25f,NeedQueuedApplies,PollQueuedApplies,applyScratch.Clear);
            nativePump=NewPump("native",1f,()=>nativeSessions.Count!=0,PollNativeSessions,nativeScratch.Clear);
            libraryPreviewPump=NewPump("inspect",.10f,NeedLibraryPreviews,PollLibraryPreviews,previewScratch.Clear);
            ioPump=NewPump("io",.10f,()=>libraryIo.Count!=0,PollLibraryIo,ioScratch.Clear);
            editorPrunePump=NewPump("editor-prune",30f,()=>editors.Count!=0||moderationUi.Count!=0,PruneEditors,()=>{editorPruneScratch.Clear();modPruneScratch.Clear();});
            libraryPrunePump=NewPump("library-prune",30f,()=>libraryUis.Count!=0,PruneLibraries,libraryPruneScratch.Clear);
            cooldownPump=NewPump("cooldown",60f,()=>cooldown.Count!=0||libraryActionCooldown.Count!=0,PruneCooldown,()=>{cooldownScratch.Clear();libraryCooldownScratch.Clear();});
            workPumps=new[]{mapPump,basePump,pickerPump,applyPump,nativePump,libraryPreviewPump,ioPump,editorPrunePump,libraryPrunePump,cooldownPump};
        }
        private void WakePump(WorkPump pump)
        {
            if(stopping||pump==null||pump.Handle!=null||!pump.Needed())return;
            pump.Handle=timer.Every(pump.Interval,pump.Callback);pump.Starts++;
        }
        private void StopPump(WorkPump pump)
        {
            if(pump==null||pump.Handle==null)return;
            var handle=pump.Handle;pump.Handle=null;budgetWait.Remove(pump);handle.Destroy();pump.Stops++;
        }
        private void TickPump(WorkPump pump)
        {
            long started=Stopwatch.GetTimestamp();pump.Calls++;
            try
            {
                if(stopping||!pump.Needed()){pump.EmptyCalls++;return;}
                if(pump==libraryPreviewPump)
                {
                    CheckLibraryPreviewSafety();
                    if(!NeedLibraryPreviewWork()){budgetWait.Remove(pump);return;}
                }
                if(BudgetedPump(pump))
                {
                    if(!AdmitPump(pump))return;
                    long workStarted=Stopwatch.GetTimestamp();
                    try{pump.Poll();}finally{ChargePump(Stopwatch.GetTimestamp()-workStarted);}
                }
                else pump.Poll();
            }
            catch(Exception ex)
            {
                // Do not let an unexpected callback exception silently strand an armed pump.
                pump.Failures++;
                if(Time.realtimeSinceStartup>=pump.NextErrorLog)
                {
                    pump.NextErrorLog=Time.realtimeSinceStartup+30f;
                    PrintWarning("Work pump "+pump.Name+": "+ex.GetBaseException().Message);
                }
            }
            finally
            {
                // Clear references even on failure, cancellation or an early break.
                if(pump.Cleanup!=null)pump.Cleanup();
                if(stopping||!pump.Needed())StopPump(pump);
                long ticks=Stopwatch.GetTimestamp()-started;pump.Ticks+=ticks;pump.MaxTicks=Math.Max(pump.MaxTicks,ticks);RecordLatency(pump.Latency,ticks);
            }
        }
        private void StopAllPumps()
        {
            if(workPumps==null)return;
            foreach(var pump in workPumps)StopPump(pump);
        }
        private static void RecordLatency(long[] buckets,long ticks)
        {
            double ms=ticks*1000.0/Stopwatch.Frequency;
            buckets[ms<1?0:ms<4?1:ms<10?2:ms<25?3:ms<50?4:ms<100?5:6]++;
        }
        private readonly long[] baseCaptureLatency=new long[7],basePublishLatency=new long[7],viewLatency=new long[7],libraryFallbackLatency=new long[7];
        private long managedDecodeCount,managedDecodeFallback,managedDecodeTicks,baseCaptureOps,basePublishTicks,basePublishMax;
        private void ReportLatency(BasePlayer p)
        {
            ChatReply(p,"Managed preview PNG enabled: "+settings.EnableManagedPreviewPng+"; decoded/fallback: "+Interlocked.Read(ref managedDecodeCount)+"/"+Interlocked.Read(ref managedDecodeFallback)+"; worker decode ms: "+Ms(Interlocked.Read(ref managedDecodeTicks))+"; base capture steps: "+baseCaptureOps+"; base publish total/max ms: "+Ms(basePublishTicks)+"/"+Ms(basePublishMax));
            ChatReply(p,"Latency buckets <1/1-3.99/4-9.99/10-24.99/25-49.99/50-99.99/100+ ms: view "+string.Join("/",viewLatency)+"; base capture "+string.Join("/",baseCaptureLatency)+"; base publish "+string.Join("/",basePublishLatency)+"; library Unity fallback "+string.Join("/",libraryFallbackLatency));
            ChatReply(p,"Render capture/fallback/publish max ms: "+Ms(renderCaptureMax)+"/"+Ms(renderFallbackMax)+"/"+Ms(renderPublishMax)+"; buckets capture "+string.Join("/",renderCaptureLatency)+"; fallback "+string.Join("/",renderFallbackLatency)+"; publish "+string.Join("/",renderPublishLatency));
            if(workPumps!=null)
            {
                var details=new System.Text.StringBuilder();
                foreach(var pump in workPumps)if(pump.Calls!=0){if(details.Length>0)details.Append(" | ");details.Append(pump.Name).Append(' ').Append(string.Join("/",pump.Latency)).Append(" (max ").Append(Ms(pump.MaxTicks)).Append(" ms)");}
                if(details.Length>0)ChatReply(p,"Pump latency buckets: "+details);
            }
        }
        private static long AddPayload(HashSet<Array> seen,Array data,int stride)
        {return data!=null&&seen.Add(data)?(long)data.Length*stride:0;}
        private void ReportIdlePerformance(BasePlayer p)
        {
            long calls=0,empty=0,starts=0,stops=0,ticks=0,max=0,failures=0;int active=0;
            var detail=new System.Text.StringBuilder();
            if(workPumps!=null)foreach(var pump in workPumps)
            {
                calls+=pump.Calls;empty+=pump.EmptyCalls;starts+=pump.Starts;stops+=pump.Stops;ticks+=pump.Ticks;max=Math.Max(max,pump.MaxTicks);failures+=pump.Failures;
                if(pump.Handle!=null)active++;
                if(detail.Length>0)detail.Append(" | ");
                detail.Append(pump.Name).Append(':').Append(pump.Calls).Append(pump.Handle!=null?"*":"");
            }
            ChatReply(p,"Work pumps active: "+active+"/10; callbacks: "+calls+"; no-work callbacks: "+empty+"; errors: "+failures+"; starts/stops: "+starts+"/"+stops+"; total/max ms: "+Ms(ticks)+"/"+Ms(max)+"; uptime s: "+((Stopwatch.GetTimestamp()-pumpStartedAt)/(double)Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
            ChatReply(p,"Pump calls (* armed): "+detail);
            int queued=0;foreach(var work in libraryIo.Values)if(work.Task==null)queued++;
            ChatReply(p,"Capacity current/peak/limit: editors "+editors.Count+"/"+peakEditors+"/"+settings.MaxOpenEditors+"; native "+nativeSessions.Count+"/"+peakNative+"/"+settings.MaxNativeSessions+"; libraries "+libraryUis.Count+"/"+peakLibraries+"/"+settings.MaxOpenLibraries+"; inspections "+activeLibraryPreviews.Count+"/"+peakInspections+"/"+Math.Min(settings.MaxLibraryPreviews,settings.MaxOpenEditors)+"; rejected "+admissionRejected);
            ChatReply(p,"Pump soft budget: "+settings.MainThreadPumpBudgetMs+" ms/frame; deferred "+budgetDeferred+"; over-budget operations "+budgetOverruns+"; max charged frame "+Ms(budgetMaxFrame)+" ms; waiting pumps "+budgetWait.Count+"; session reservation "+SessionReservation(editors.Count,activeLibraryPreviews.Count)+"/"+settings.SessionReservationMiB+" MiB (estimate, not RAM cap)");
            ChatReply(p,"Library queue waiting/total/peak/limit: "+queued+"/"+libraryIo.Count+"/"+peakLibraryQueue+"/"+settings.MaxPendingLibraryOperations+"; starts "+libraryQueuedStarts+"; expired "+libraryQueueExpired+"; wait max "+Ms(libraryQueueWaitMax)+" ms; wait buckets 0-99/100-499/500-999/1000-4999/5000+ ms: "+string.Join("/",libraryWaitBuckets));
            // Estimate known retained managed payloads, not process RSS or a GC heap snapshot.
            // Count shared arrays/maps only once. Active worker-only references, object
            // overhead and Unity/FileStorage native allocations are deliberately excluded.
            var arrays=new HashSet<Array>();var maps=new HashSet<VisualMap>();long cached=CacheBytes(),extraMaps=0,editorBytes=0,inspectBytes=0,ioBytes=0;
            foreach(var map in modelCache.Values)maps.Add(map);
            long blanks=AddPayload(arrays,blankHead,4)+AddPayload(arrays,blankBody,4);
            foreach(var e in editors.Values)
            {
                if(e.Visual!=null&&maps.Add(e.Visual))extraMaps+=e.Visual.Bytes;
                if(e.UiMap!=null&&maps.Add(e.UiMap))extraMaps+=e.UiMap.Bytes;
                if(e.BasePreview!=null){var b=e.BasePreview;if(b.Map!=null&&maps.Add(b.Map))extraMaps+=b.Map.Bytes;editorBytes+=AddPayload(arrays,b.RawHead,1)+AddPayload(arrays,b.RawBody,1)+AddPayload(arrays,b.HeadPixels,4)+AddPayload(arrays,b.BodyPixels,4);}
                editorBytes+=AddPayload(arrays,e.Source,4)+AddPayload(arrays,e.StagePixels,4)+AddPayload(arrays,e.CachedHead,4)+AddPayload(arrays,e.CachedBody,4)+AddPayload(arrays,e.WorkPixels,4);
                foreach(var layer in e.Layers){editorBytes+=AddPayload(arrays,layer.Source,4);if(layer.Map!=null&&maps.Add(layer.Map))extraMaps+=layer.Map.Bytes;}
                if(e.Applied!=null){editorBytes+=AddPayload(arrays,e.Applied.Base,1);foreach(var layer in e.Applied.Layers){editorBytes+=AddPayload(arrays,layer.Source,4);if(layer.Map!=null&&maps.Add(layer.Map))extraMaps+=layer.Map.Bytes;}}
                foreach(var h in e.Undo)editorBytes+=AddPayload(arrays,h.Data,1);
                foreach(var h in e.Redo)editorBytes+=AddPayload(arrays,h.Data,1);
            }
            foreach(var ui in libraryUis.Values)
            {
                var v=ui.Preview;if(v==null)continue;
                inspectBytes+=AddPayload(arrays,v.Head,4)+AddPayload(arrays,v.Body,4);
                if(v.Pair!=null)inspectBytes+=AddPayload(arrays,v.Pair.Head,1)+AddPayload(arrays,v.Pair.Body,1);
            }
            foreach(var work in libraryIo.Values)if(work.Captured!=null)ioBytes+=AddPayload(arrays,work.Captured.Head,1)+AddPayload(arrays,work.Captured.Body,1);
            ChatReply(p,"Known retained payload estimate (MiB): maps "+MiB(cached)+"; extra editor maps "+MiB(extraMaps)+"; blank textures "+MiB(blanks)+"; editor arrays "+MiB(editorBytes)+"; inspection arrays "+MiB(inspectBytes)+"; queued I/O captures "+MiB(ioBytes)+"; library PNG cache "+MiB(libraryCacheBytes)+"; total "+MiB(cached+extraMaps+blanks+editorBytes+inspectBytes+ioBytes+libraryCacheBytes)+". Excludes worker-only/native allocations and object overhead.");
            ChatReply(p,"Server-wide managed heap estimate (not plugin RAM): "+MiB(GC.GetTotalMemory(false))+" MiB; native sessions: "+nativeSessions.Count+"; moderation screens: "+moderationUi.Count+"; import/library cooldown entries: "+cooldown.Count+"/"+libraryActionCooldown.Count);
        }
        private static string MiB(long bytes){return (bytes/1048576.0).ToString("0.00",CultureInfo.InvariantCulture);}

        // Moderation: server console or explicit delegated permission. Native player tattoos
        // are modified only through ApplyTattoo, never by directly changing CRC fields.
        private const string ModRoot="TSA.Moderation";
        private readonly HashSet<ulong> importBans=new HashSet<ulong>();
        private readonly Dictionary<ulong,ModerationUi> moderationUi=new Dictionary<ulong,ModerationUi>();
        private string modFolder;
        private bool modReady;
        private Action<string> consoleModerationReply;
        private sealed class ModerationUi
        {
            public BasePlayer Player;
            public ulong Owner, Target;
            public int Page;
            public float Last;
            public string Token=Guid.NewGuid().ToString("N"), Head="", Body="", Mode="fit", Search="", Filter="all";
            public string[] Pending;
            public ulong PendingTarget;
            public uint PendingHead,PendingBody;
            public float PendingUntil;
        }
        private static bool SteamId(string value,out ulong id)
        {
            return ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out id)
                && id>=76561197960265728UL && id<=76561202255233023UL;
        }
        private void InitModeration()
        {
            modFolder=Path.Combine(Oxide.Core.Interface.Oxide.DataDirectory,"TattooSignArtist","moderation");
            try
            {
                Directory.CreateDirectory(modFolder);
                string path=Path.Combine(modFolder,"bans.txt");
                if(File.Exists(path))foreach(string line in File.ReadAllLines(path))
                {
                    if(string.IsNullOrWhiteSpace(line))continue;
                    ulong id;
                    if(!SteamId(line.Trim(),out id))throw new InvalidDataException("Invalid ban record.");
                    importBans.Add(id);
                }
                modReady=true;
            }
            catch(Exception ex){modReady=false;PrintError("Moderation storage unavailable; imports disabled: "+ex.Message);}
        }
        private bool ImportBanned(ulong id){return !modReady||importBans.Contains(id);}
        private bool CanModerate(BasePlayer actor)
        {
            return !stopping && modReady && (ReferenceEquals(actor,null) ||
                (actor!=null && actor.IsConnected && permission.UserHasPermission(actor.UserIDString,AdminPerm)));
        }
        private void AdminReply(BasePlayer actor,string message)
        {
            if(ReferenceEquals(actor,null)){if(consoleModerationReply!=null)consoleModerationReply(message);else Puts(message);return;}
            if(actor!=null&&actor.IsConnected)ChatReply(actor,message);
        }
        private static string ActorId(BasePlayer actor)
        {return ReferenceEquals(actor,null)?"server-console":actor!=null?actor.UserIDString:"disconnected";}
        private bool TargetReady(BasePlayer p)
        {return p!=null&&p.net!=null&&FileStorage.server!=null&&!p.IsDead()&&!p.HasTattooArtist()&&!NativeBusy(p.userID);}

        // Native character editor integration. The target owns the session and
        // Rust renders the actual character on the artist's client. Custom PNG
        // previews remain in the placement editor: never replace base textures
        // while Rust has pending native paint data.
        private sealed class NativeSession
        {
            public BasePlayer Actor, Target;
            public ulong ActorId, TargetId;
            public uint Head, Body;
            public bool Remote, CloseRequested;
        }
        private readonly Dictionary<ulong, NativeSession> nativeSessions = new Dictionary<ulong, NativeSession>();

        private bool NativeBusy(ulong id)
        {
            foreach(var session in nativeSessions.Values)
                if(session.ActorId==id||session.TargetId==id)return true;
            return false;
        }

        private bool NativeActive(NativeSession session)
        {
            return session.Target!=null&&session.Actor!=null
                && session.Target.TattooArtist==session.Actor;
        }

        private bool PersonalPermission(BasePlayer p)
        {
            return p!=null&&p.IsConnected&&!ImportBanned(p.userID)
                && (permission.UserHasPermission(p.UserIDString, Perm)
                    || (p.IsAdmin&&!settings.RequirePermissionForAdmins));
        }

        // Native self-editing is independent of custom imports and moderator permissions.
        // Existing plugin import bans still cover personal sessions opened through this plugin.
        private bool NativePermission(BasePlayer p)
        {
            return !stopping&&p!=null&&p.IsConnected&&!ImportBanned(p.userID)
                &&permission.UserHasPermission(p.UserIDString,NativePerm);
        }

        private void StartNativeEditor(BasePlayer actor,BasePlayer target,bool remote,Editor source=null)
        {
            if(actor==null||!actor.IsConnected||stopping)return;
            if(!settings.EnableNative3D){ChatReply(actor,"Experimental Native 3D mode is disabled in the server configuration.");return;}
            if(remote)
            {
                if(!CanModerate(actor)){ChatReply(actor,"Tattoo moderation requires "+AdminPerm+".");return;}
            }
            else if(!NativePermission(actor))
            {
                ChatReply(actor,ImportBanned(actor.userID)?"TattooSignArtist: personal native sessions are restricted.":"Native tattoo editing requires "+NativePerm+".");return;
            }
            if(!remote&&target!=actor)return;
            if(!TargetReady(target)||actor.IsDead()||actor.IsWounded()||actor.HasTattooArtist()||NativeBusy(actor.userID))
            {ChatReply(actor,"Native 3D unavailable: both players must be alive and outside other tattoo sessions.");return;}
            if(remote&&Vector3.Distance(actor.transform.position,target.transform.position)>2.5f)
            {ChatReply(actor,"Stand within 2.5 metres of the target before opening Native 3D.");return;}
            if(RemoteLocked(target.userID,source)||RemoteLocked(actor.userID,source))
            {ChatReply(actor,"Another moderator is editing one of these players.");return;}
            if(jobs.ContainsKey(actor.userID)||jobs.ContainsKey(target.userID))
            {ChatReply(actor,"Finish or cancel the active plugin import first.");return;}
            foreach(var job in jobs.Values)
                if(job.Admin&&job.Actor==actor){ChatReply(actor,"Finish the active moderation import first.");return;}
            // An artist can also be in a native session opened outside this plugin.
            foreach(var player in ModerationPlayers())
                if(player.TattooArtist==actor){ChatReply(actor,"Close the existing native tattoo session first.");return;}
            Editor open;
            if(editors.TryGetValue(actor.userID,out open))
            {
                if((open.Remote&&open.Target!=target)||open.Busy||open.HasStage||open.RenderJob!=null
                    ||open.PendingRender||open.PreviewTimer!=null||HasUnsaved(open))
                {ChatReply(actor,"Apply or close the pending placement editor first. Native 3D starts a separate session.");return;}
            }
            if(target!=actor&&editors.ContainsKey(target.userID))
            {ChatReply(actor,"The target has an open plugin editor. Ask them to close it, or use admin cancel first.");return;}

            if(nativeSessions.Count>=settings.MaxNativeSessions){admissionRejected++;ChatReply(actor,"Native editor capacity reached. Try again when another session closes.");return;}
            var session=new NativeSession{Actor=actor,Target=target,ActorId=actor.userID,TargetId=target.userID,
                Head=target.tattooHeadCrc,Body=target.tattooBodyCrc,Remote=remote};
            try
            {
                if(remote)
                {
                    byte[] oldHead=Existing(target,0),oldBody=Existing(target,1);
                    if(!ValidAdminTexture(oldHead,0)||!ValidAdminTexture(oldBody,1))
                        throw new InvalidDataException("Existing tattoo cannot be backed up safely.");
                    Audit(actor,session.TargetId,"native-3d","requested old="+session.Head+"/"+session.Body);
                    SaveBackup(session.TargetId,oldHead,oldBody);
                    QuarantineLibrary(session.TargetId);
                }
                CloseEditor(actor);CloseModeration(actor);CloseLibrary(actor);
                // Register before starting, so nested hooks cannot open a second
                // plugin session. No auth-level elevation or arbitrary RPCs.
                nativeSessions[session.ActorId]=session;RecordCapacity();WakePump(nativePump);
                if(!target.StartTattooSession(actor))
                {
                    nativeSessions.Remove(session.ActorId);
                    if(remote)AuditResult(actor,session.TargetId,"native-3d","start-rejected");
                    ChatReply(actor,"Rust rejected the native tattoo session. Reopen /tsil gui or the moderation editor.");
                    return;
                }
                if(remote)
                {
                    AuditResult(actor,session.TargetId,"native-3d","started");
                    if(target.IsConnected&&target!=actor)ChatReply(target,"A server moderator opened your native tattoo editor.");
                }
                ChatReply(actor,"Native 3D opened. Use Rust's native tools. Finish or discard there before reopening TattooSignArtist. Plugin placement history is not transferred.");
            }
            catch(Exception ex)
            {
                if(!NativeActive(session))nativeSessions.Remove(session.ActorId);
                if(remote)AuditResult(actor,session.TargetId,"native-3d","start-error");
                ChatReply(actor,"Native 3D could not start: "+ex.GetBaseException().Message);
            }
        }

        private void RequestNativeClose(NativeSession session)
        {
            if(session.CloseRequested||!NativeActive(session))return;
            session.CloseRequested=true;
            try { session.Target.RequestEndTattooSession(); }
            catch(Exception ex){PrintWarning("Native tattoo close request failed: "+ex.GetBaseException().Message);}
        }

        private void PollNativeSessions()
        {
            foreach(var session in Snapshot(nativeScratch,nativeSessions.Values))
            {
                if(!NativeActive(session))
                {
                    nativeSessions.Remove(session.ActorId);
                    if(session.Remote)
                    {
                        string detail=session.Target==null?"ended target-unavailable":
                            "ended crc="+session.Target.tattooHeadCrc+"/"+session.Target.tattooBodyCrc;
                        AuditResult(session.Actor,session.TargetId,"native-3d",detail);
                        if(session.Target!=null&&session.Target.IsConnected&&session.Target!=session.Actor
                            &&(session.Head!=session.Target.tattooHeadCrc||session.Body!=session.Target.tattooBodyCrc))
                            ChatReply(session.Target,"Your tattoos were modified by a server moderator.");
                    }
                    if(!session.Remote&&!session.CloseRequested&&NativePermission(session.Actor)
                       &&(session.Head!=session.Actor.tattooHeadCrc||session.Body!=session.Actor.tattooBodyCrc))
                        TrySaveRecovery(session.Actor);
                    if(session.Actor!=null&&session.Actor.IsConnected)
                        ChatReply(session.Actor,session.Remote?"Native session ended. Use /tsil admin gui to reopen moderation.":"Native session ended. Use /tattoo or /tsil native to open your native editor again.");
                    continue;
                }
                bool permitted=session.Remote?CanModerate(session.Actor):NativePermission(session.Actor);
                if(!permitted||!settings.EnableNative3D)RequestNativeClose(session);
            }
        }

        private void NativeStatus(BasePlayer actor)
        {
            NativeSession session;
            if(!nativeSessions.TryGetValue(actor.userID,out session))
            {ChatReply(actor,"No TattooSignArtist native session. Native 3D is "+(settings.EnableNative3D?"enabled":"disabled")+".");return;}
            ChatReply(actor,"Native 3D target: "+session.TargetId+". Finish or discard inside Rust's native editor. Custom PNG placement is separate.");
        }

        private bool ImportAllowed(BasePlayer p,Job job)
        {
            if(job.Editor!=null)return EditorAllowed(p,job.Editor);
            if(!job.Admin)return Allowed(p);
            bool ok=CanModerate(job.Actor)&&TargetReady(p)&&p.tattooHeadCrc==job.BaseHead&&p.tattooBodyCrc==job.BaseBody;
            if(!ok)job.Cancelled=true;
            return ok;
        }
        private void ImportReply(BasePlayer p,Job job,string message)
        {if(job.Admin)AdminReply(job.Actor,message);else if(p!=null)ChatReply(p,message);}
        private List<BasePlayer> ModerationPlayers()
        {
            var result=new List<BasePlayer>();
            var seen=new HashSet<ulong>();
            foreach(var p in BasePlayer.activePlayerList)
                if(p!=null&&seen.Add(p.userID))result.Add(p);
            foreach(var p in BasePlayer.sleepingPlayerList)
                if(p!=null&&seen.Add(p.userID))result.Add(p);
            result.Sort((a,b)=>{int c=StringComparer.OrdinalIgnoreCase.Compare(a.displayName,b.displayName);return c!=0?c:((ulong)a.userID).CompareTo((ulong)b.userID);});
            return result;
        }
        private BasePlayer ResolveModerationPlayer(string input,out string error)
        {
            error=null;
            if(string.IsNullOrWhiteSpace(input)){error="Specify a SteamID64 or player name.";return null;}
            ulong id;
            var players=ModerationPlayers();
            if(SteamId(input,out id))
            {
                foreach(var p in players)if(p.userID==id)return p;
                error="No online or sleeping player with that SteamID64.";return null;
            }
            var exact=new List<BasePlayer>();var partial=new List<BasePlayer>();
            foreach(var p in players)
            {
                string name=p.displayName??"";
                if(name.Equals(input,StringComparison.OrdinalIgnoreCase))exact.Add(p);
                else if(name.IndexOf(input,StringComparison.OrdinalIgnoreCase)>=0)partial.Add(p);
            }
            var matches=exact.Count>0?exact:partial;
            if(matches.Count==1)return matches[0];
            error=matches.Count==0?"Player not found.":"Ambiguous name; use SteamID64.";
            return null;
        }
        private string BackupPath(ulong id){return Path.Combine(modFolder,id.ToString(CultureInfo.InvariantCulture)+".backup");}
        private static void AtomicWrite(string path,Action<Stream> write)
        {
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {write(file);file.Flush(true);}
                if(File.Exists(path))File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        private string HistoryFolder(ulong id)
        {return Path.Combine(modFolder,"history",id.ToString(CultureInfo.InvariantCulture));}
        private string[] HistoryFiles(ulong id)
        {
            string folder=HistoryFolder(id);if(!Directory.Exists(folder))return new string[0];
            var files=Directory.GetFiles(folder,"*.backup");Array.Sort(files,StringComparer.Ordinal);Array.Reverse(files);return files;
        }
        private void ArchiveBackup(ulong id)
        {
            string old=BackupPath(id);if(!File.Exists(old))return;
            try
            {
                string folder=HistoryFolder(id);Directory.CreateDirectory(folder);
                string name=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".backup";
                File.Copy(old,Path.Combine(folder,name),false);
                var files=HistoryFiles(id);for(int i=settings.MaxModerationBackups;i<files.Length;i++)File.Delete(files[i]);
            }
            catch(Exception ex){PrintWarning("Moderation backup archive failed: "+ex.GetBaseException().Message);}
        }
        private void SaveBackup(ulong id,byte[] head,byte[] body)
        {
            ArchiveBackup(id);
            AtomicWrite(BackupPath(id),stream=>{
                using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
                {writer.Write(0x54534142);writer.Write(1);writer.Write(head.Length);writer.Write(body.Length);writer.Write(head);writer.Write(body);}
            });
        }
        private void LoadBackup(ulong id,out byte[] head,out byte[] body)
        {ReadBackupFile(BackupPath(id),out head,out body);}
        private string ArchivedBackupPath(ulong id,string name)
        {
            if(string.IsNullOrEmpty(name)||name.Length>40)throw new InvalidDataException("Invalid backup ID.");
            foreach(char c in name)if(!char.IsLetterOrDigit(c)&&c!='-')throw new InvalidDataException("Invalid backup ID.");
            string path=Path.Combine(HistoryFolder(id),name+".backup");
            if(!File.Exists(path))throw new FileNotFoundException("Backup ID not found.");
            return path;
        }
        private void ReadBackupFile(string path,out byte[] head,out byte[] body)
        {
            using(var stream=File.OpenRead(path))
            using(var reader=new BinaryReader(stream))
            {
                if(reader.ReadInt32()!=0x54534142||reader.ReadInt32()!=1)throw new InvalidDataException("Unknown backup format.");
                int h=reader.ReadInt32(),b=reader.ReadInt32();
                if(h<0||h>NativeLimit(0)||b<0||b>NativeLimit(1)||stream.Length-stream.Position!=(long)h+b)
                    throw new InvalidDataException("Invalid backup length.");
                head=reader.ReadBytes(h);body=reader.ReadBytes(b);
            }
        }
        private void Audit(BasePlayer actor,ulong id,string action,string detail)
        {
            // No URLs or player-controlled names in the audit log.
            File.AppendAllText(Path.Combine(modFolder,"audit.log"),DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture)
                +" actor="+ActorId(actor)+" target="+id+" action="+action+" "+detail+Environment.NewLine);
        }
        private void AuditResult(BasePlayer actor,ulong id,string action,string detail)
        {
            try{Audit(actor,id,action,detail);}catch(Exception ex){PrintWarning("Moderation audit write failed: "+ex.Message);}
        }
        private void CancelTargetWork(BasePlayer target)
        {
            if(target==null)return;
            CancelLibraryIo(target.userID);
            CloseTargetEditors(target);
            Job job;if(jobs.TryGetValue(target.userID,out job))Cancel(job);
        }
        private void SetImportBan(BasePlayer actor,ulong id,bool ban)
        {
            if(!CanModerate(actor))return;
            bool was=importBans.Contains(id);
            if(was==ban){AdminReply(actor,ban?"Already import-banned.":"Not import-banned.");return;}
            try
            {
                var next=new HashSet<ulong>(importBans);
                if(ban)next.Add(id);else next.Remove(id);
                Audit(actor,id,ban?"ban":"unban","requested");
                AtomicWrite(Path.Combine(modFolder,"bans.txt"),stream=>{
                    using(var writer=new StreamWriter(stream,new System.Text.UTF8Encoding(false),1024,true))
                    {foreach(ulong entry in next)writer.WriteLine(entry.ToString(CultureInfo.InvariantCulture));}
                });
                importBans.Clear();foreach(ulong entry in next)importBans.Add(entry);
                if(ban)
                {
                    CancelLibraryIo(id);
                    string error;var target=ResolveModerationPlayer(id.ToString(CultureInfo.InvariantCulture),out error);
                    if(target!=null){CancelTargetWork(target);CloseLibrary(target);}
                }
                AuditResult(actor,id,ban?"ban":"unban","success");
                AdminReply(actor,(ban?"Import-banned ":"Import-unbanned ")+id+". Native Rust tattoo tools are unaffected.");
            }
            catch(Exception ex){AdminReply(actor,"Ban update failed: "+ex.Message);AuditResult(actor,id,ban?"ban":"unban","failed");}
        }
        private static bool ValidAdminTexture(byte[] data,int region)
        {
            return data!=null && (data.Length==0 || (data.Length<=NativeLimit(region)
                && ImageProcessing.IsValidPNG(data,region==0?512:2048,region==0?512:1024)));
        }
        private void AdminApply(BasePlayer actor,BasePlayer target,byte[] head,byte[] body,string action,uint baseHead,uint baseBody,Editor keep=null)
        {
            if(!CanModerate(actor)||(keep!=null&&(!EditorAllowed(actor,keep)||keep.Target!=target)))return;
            if(!TargetReady(target)){AdminReply(actor,"Target unavailable: must be alive, spawned and outside the native tattoo editor.");return;}
            ulong id=target.userID;
            if(target.tattooHeadCrc!=baseHead||target.tattooBodyCrc!=baseBody)
            {AdminReply(actor,"Target tattoos changed during the operation. Retry.");return;}
            try
            {
                byte[] oldHead=Existing(target,0),oldBody=Existing(target,1);
                if(head==null)head=oldHead;if(body==null)body=oldBody;
                if(!ValidAdminTexture(head,0)||!ValidAdminTexture(body,1))
                    throw new InvalidDataException("Native PNG validation failed; no change made.");
                uint h=head.Length==0?0U:FileStorage.ComputeCrc(head),b=body.Length==0?0U:FileStorage.ComputeCrc(body);
                if((h==0&&head.Length!=0)||(b==0&&body.Length!=0))throw new InvalidDataException("Invalid texture CRC.");
                if(h==baseHead&&b==baseBody){if(action.StartsWith("clear-",StringComparison.Ordinal))QuarantineLibrary(id);AdminReply(actor,"Target already has the requested tattoos.");return;}
                if(!ValidAdminTexture(oldHead,0)||!ValidAdminTexture(oldBody,1))
                    throw new InvalidDataException("Existing texture cannot be safely backed up.");
                Audit(actor,id,action,"requested old="+baseHead+"/"+baseBody+" new="+h+"/"+b);
                SaveBackup(id,oldHead,oldBody);
                QuarantineLibrary(id);
                // Closing the target's editor discards all pending previews and undo history.
                // Do not cancel this administrative import itself.
                CloseTargetEditors(target,keep);
                target.ApplyTattoo(ReferenceEquals(actor,null)?target:actor,head,body);
                if(target.tattooHeadCrc!=h||target.tattooBodyCrc!=b)
                {
                    AuditResult(actor,id,action,"native-result-mismatch actual="+target.tattooHeadCrc+"/"+target.tattooBodyCrc);
                    AdminReply(actor,"Native result differs from request. Previous textures are backed up; inspect before restoring.");return;
                }
                AuditResult(actor,id,action,"success");
                AdminReply(actor,"Tattoo "+action+" completed for "+id+". Previous textures backed up.");
                if(target.IsConnected&&target!=actor)ChatReply(target,"Your tattoos were modified by a server moderator.");
            }
            catch(Exception ex)
            {
                AuditResult(actor,id,action,"failed");
                AdminReply(actor,"Tattoo moderation failed: "+ex.GetBaseException().Message);
            }
        }
        private const string AdminHelp="TattooSignArtist moderation\n"
            +"clear <player> <head|body|both>\ninspect <player>\nbackups <player>\nrestore <player> [backup-id]\n"
            +"ban <player|SteamID64>\nunban <player|SteamID64>\n"
            +"set <player> head|body <url> [fit|stretch|crop] [background]\n"
            +"set <player> both <head-url> <body-url> [mode] [background]\n"
            +"library <player|SteamID64> [list|lock|release|purge|delete|deleteall]\n"
            +"cancel <player>\nedit <player> (in-game visual editor)\nnative <player> (experimental native 3D, nearby)\ngui\nUse /tsil admin ... or tattoosignartist.admin ... in console.";
        [ConsoleCommand("tattoosignartist.admin")]
        private void AdminConsole(ConsoleSystem.Arg arg)
        {
            BasePlayer actor=arg.Player();
            // A client connection without a valid player must never become server console.
            if(ReferenceEquals(actor,null)&&arg.Connection!=null){arg.ReplyWith("Access denied.");return;}
            if(!CanModerate(actor)){arg.ReplyWith("Tattoo moderation permission required.");return;}
            var args=new string[arg.Args?.Length??0];for(int i=0;i<args.Length;i++)args[i]=arg.GetString(i,"");
            if(!ReferenceEquals(actor,null)){HandleAdmin(actor,args);return;}
            var previous=consoleModerationReply;
            consoleModerationReply=message=>arg.ReplyWith(message);
            try{HandleAdmin(null,args);}
            finally{consoleModerationReply=previous;}
        }
        private void HandleAdmin(BasePlayer actor,string[] args)
        {
            if(!CanModerate(actor)){AdminReply(actor,"Tattoo moderation requires "+AdminPerm+".");return;}
            string op=args.Length==0?"help":args[0].ToLowerInvariant();
            if(op=="help"){AdminReply(actor,AdminHelp);return;}
            if(op=="library"){HandleLibraryAdmin(actor,args);return;}
            if(op=="gui"){if(ReferenceEquals(actor,null))AdminReply(actor,"GUI requires an in-game moderator.");else OpenModeration(actor);return;}
            if(args.Length<2){AdminReply(actor,AdminHelp);return;}
            string error;
            ulong id;
            BasePlayer target=null;
            if((op=="ban"||op=="unban")&&SteamId(args[1],out id))
            {if(args.Length!=2){AdminReply(actor,AdminHelp);return;}SetImportBan(actor,id,op=="ban");return;}
            target=ResolveModerationPlayer(args[1],out error);
            if(target==null){AdminReply(actor,error);return;}
            id=target.userID;
            if(op=="native"&&args.Length==2)
            {
                if(ReferenceEquals(actor,null))AdminReply(actor,"Native 3D requires an in-game moderator.");
                else StartNativeEditor(actor,target,true);
                return;
            }
            if(op=="edit"&&args.Length==2)
            {
                if(ReferenceEquals(actor,null))AdminReply(actor,"Visual editing requires an in-game moderator.");
                else OpenRemoteEditor(actor,target);
                return;
            }
            if(op=="backups"&&args.Length==2)
            {
                try
                {
                    var files=HistoryFiles(id);string msg="Backups for "+id+": "+(File.Exists(BackupPath(id))?"latest available":"no latest backup");
                    foreach(string file in files)msg+="\n"+Path.GetFileNameWithoutExtension(file)+" UTC";
                    AdminReply(actor,msg+"\nRestore: /tsil admin restore <player> [backup-id]");
                }
                catch(Exception ex){AdminReply(actor,"Backup listing failed: "+ex.GetBaseException().Message);}
                return;
            }
            if(op=="inspect"&&args.Length==2)
            {
                AdminReply(actor,"Player "+id+" ("+(target.IsConnected?"online":"sleeping")+") | head CRC="+target.tattooHeadCrc
                    +" | body CRC="+target.tattooBodyCrc+" | plugin import ban="+ImportBanned(id)
                    +" | backup="+File.Exists(BackupPath(id))+" | active import="+jobs.ContainsKey(id)+" | moderator editing="+RemoteLocked(id));return;
            }
            if((op=="ban"||op=="unban")&&args.Length==2){SetImportBan(actor,id,op=="ban");return;}
            if(op=="cancel"&&args.Length==2){CancelTargetWork(target);AdminReply(actor,NativeBusy(id)?"Plugin imports cancelled. A native tattoo session must be finished or discarded in Rust before further changes.":"Target editor closed and pending import cancelled.");return;}
            if(!TargetReady(target)){AdminReply(actor,"Target must be alive, spawned and outside the native tattoo editor.");return;}
            if(op=="clear"&&args.Length==3)
            {
                string part=args[2].ToLowerInvariant();
                if(part!="head"&&part!="body"&&part!="both"){AdminReply(actor,AdminHelp);return;}
                CancelTargetWork(target);
                AdminApply(actor,target,part=="body"?null:Empty,part=="head"?null:Empty,"clear-"+part,target.tattooHeadCrc,target.tattooBodyCrc);return;
            }
            if(op=="restore"&&(args.Length==2||args.Length==3))
            {
                try
                {
                    byte[] head,body;if(args.Length==2)LoadBackup(id,out head,out body);else ReadBackupFile(ArchivedBackupPath(id,args[2]),out head,out body);
                    if(!ValidAdminTexture(head,0)||!ValidAdminTexture(body,1))throw new InvalidDataException("Invalid backup texture.");
                    CancelTargetWork(target);
                    AdminApply(actor,target,head,body,"restore",target.tattooHeadCrc,target.tattooBodyCrc);
                }
                catch(Exception ex){AdminReply(actor,"Restore unavailable: "+ex.Message);}
                return;
            }
            if(op!="set"||args.Length<4){AdminReply(actor,AdminHelp);return;}
            Uri hu=null,bu=null;int options=4;string region=args[2].ToLowerInvariant();
            if(region=="head"){if(!TryUrl(args[3],out hu)){AdminReply(actor,"Invalid public HTTPS head image URL.");return;}}
            else if(region=="body"){if(!TryUrl(args[3],out bu)){AdminReply(actor,"Invalid public HTTPS body image URL.");return;}}
            else if(region=="both"&&args.Length>=5)
            {if(!TryUrl(args[3],out hu)||!TryUrl(args[4],out bu)){AdminReply(actor,"Invalid public HTTPS image URL.");return;}options=5;}
            else{AdminReply(actor,AdminHelp);return;}
            string mode=settings.ResizeMode;Color32 background;TryBackground(settings.BackgroundColor,out background);
            bool seenMode=false,seenBg=false;
            for(int i=options;i<args.Length;i++)
            {
                string m;Color32 c;
                if(!seenMode&&TryMode(args[i],out m)){mode=m;seenMode=true;}
                else if(!seenBg&&TryBackground(args[i],out c)){background=c;seenBg=true;}
                else{AdminReply(actor,"Invalid or duplicate resize/background option.");return;}
            }
            if(jobs.ContainsKey(id)){AdminReply(actor,"Target import is active. Use admin cancel, then retry.");return;}
            if(jobs.Count>=settings.MaxConcurrentImports){AdminReply(actor,"Server import limit reached.");return;}
            CloseTargetEditors(target);
            var job=new Job{Admin=true,Actor=actor,BaseHead=target.tattooHeadCrc,BaseBody=target.tattooBodyCrc,ResizeMode=mode,Background=background};
            jobs[id]=job;
            AdminReply(actor,"Downloading tattoo for "+id+"...");
            try{job.Routine=ServerMgr.Instance.StartCoroutine(Import(target,id,job,hu,bu));}
            catch(Exception ex){jobs.Remove(id);DisposeRequest(job);AdminReply(actor,"Could not start import: "+ex.Message);}
        }
        private void CloseModeration(BasePlayer actor)
        {
            if(actor==null)return;
            moderationUi.Remove(actor.userID);
            if(actor.IsConnected)CuiHelper.DestroyUi(actor,ModRoot);
        }
        private void OpenModeration(BasePlayer actor,ulong selected=0)
        {
            if(!CanModerate(actor)||actor==null)return;
            if(NativeBusy(actor.userID)){AdminReply(actor,"Finish or discard the native session before opening moderation.");return;}
            CloseEditor(actor);CloseModeration(actor);CloseLibrary(actor);
            var ui=new ModerationUi{Player=actor,Owner=actor.userID,Target=selected,Last=Time.realtimeSinceStartup,Mode=settings.ResizeMode};
            if(selected!=0)
            {
                var players=ModerationPlayers();
                for(int i=0;i<players.Count;i++)if(players[i].userID==selected){ui.Page=i/10;break;}
            }
            moderationUi[actor.userID]=ui;WakePump(editorPrunePump);DrawModeration(actor,ui);
        }
        private static string ModCmd(ModerationUi ui,string command){return "tsa.moderation "+ui.Token+" "+command;}

        // Art of Rust-inspired warm charcoal palette. Decorative panels are
        // inserted before controls and never touch the preview/picker transforms.
        private const string UiBackground="0.0784 0.0706 0.0627 1";
        private const string UiBackdrop="0.0392 0.0353 0.0314 1";
        private const string UiHeader="0.1216 0.1059 0.0902 1";
        private const string UiCard="0.1373 0.1216 0.1059 1";
        private const string UiBorder="0.2588 0.2235 0.1922 1";
        private const string UiInput="0.0902 0.0824 0.0745 1";
        private const string UiSecondary="0.1961 0.1725 0.1529 1";
        private const string UiSelected="0.3373 0.1529 0.1098 1";
        private const string UiPrimary="0.7333 0.2078 0.1333 1";
        private const string UiDanger="0.3686 0.1020 0.0902 1";
        private const string UiText="0.9608 0.9333 0.9098 1";
        private const string UiMuted="0.7686 0.7137 0.6588 1";
        private const string UiAccent="0.9804 0.3882 0.2706 1";
        private const string UiOutline="1 0.37 0.23 0.95";
        private const string UiMarker="1 0.37 0.23 0.95";
        private const string UiRail="0.3176 0.2784 0.2392 1";
        private const string UiThumb="0.97 0.91 0.85 1";
        private const string UiDangerEdge="0.67 0.24 0.18 1";
        private const string UiPrimaryEdge="0.95 0.40 0.27 1";
        private const string UiInputEdge="0.31 0.27 0.23 1";

        private static void ThemePanel(CuiElementContainer c,string parent,string name,float l,float b,float r,float top,string color)
        {
            c.Add(new CuiPanel{Image={Color=color},RectTransform={AnchorMin=A(l,b),AnchorMax=A(r,top)}},parent,name);
        }
        private static void ThemeCard(CuiElementContainer c,string parent,string name,float l,float b,float r,float top)
        {
            ThemePanel(c,parent,name,l,b,r,top,UiBorder);
            c.Add(new CuiPanel{Image={Color=UiCard},RectTransform={AnchorMin="0 0",AnchorMax="1 1",OffsetMin="1 1",OffsetMax="-1 -1"}},name,name+".Fill");
            // Thin top highlight creates a consistent card hierarchy without changing layout.
            c.Add(new CuiPanel{Image={Color=UiSecondary},RectTransform={AnchorMin="0 1",AnchorMax="1 1",OffsetMin="1 -3",OffsetMax="-1 -1"}},name,name+".Highlight");
        }
        // A full-screen opaque child covers the game HUD while the interactive shell
        // retains its normalized margins. No change to picker-relative coordinates.
        private static void ThemeBackdrop(CuiElementContainer c,string root,float left,float bottom,float right,float top)
        {
            float w=right-left,h=top-bottom;
            ThemePanel(c,root,root+".Theme.Backdrop",-left/w,-bottom/h,(1f-left)/w,(1f-bottom)/h,UiBackdrop);
            ThemePanel(c,root,root+".Theme.Surface",0f,0f,1f,1f,UiBackground);
        }
        private static string ThemeTitle(string section)
        {return "<b>TATTOO SIGN ARTIST</b>   <color=#827267>/</color>   <color=#FA6345>"+section+"</color>";}
        private static string ThemeLabelText(string text)
        {return ThemeSection(text)?"<b>"+text+"</b>":text;}
        // All button commands, session tokens and normalized anchors remain owned by the caller.
        // The border is a parent, not an overlay over the clickable control.
        private static void ThemeButton(CuiElementContainer c,string parent,string label,string command,string fill,float x,float y,float w,float h,bool row=false)
        {
            string edge=fill==UiSelected?UiAccent:fill==UiPrimary?UiPrimaryEdge:fill==UiDanger?UiDangerEdge:UiBorder;
            string frame="TSA.Button."+Guid.NewGuid().ToString("N");
            ThemePanel(c,parent,frame,x,y,x+w,y+h,edge);
            bool emphasis=fill==UiPrimary||fill==UiSelected;
            c.Add(new CuiButton{Button={Color=fill,Command=command},Text={Text=emphasis&&!row?"<b>"+label+"</b>":label,FontSize=13,Align=TextAnchor.MiddleCenter,Color=UiText},
                RectTransform={AnchorMin="0 0",AnchorMax="1 1",OffsetMin="1 1",OffsetMax="-1 -1"}},frame);
        }
        private static void ThemeInput(CuiElementContainer c,string parent,string name,float x,float y,float w,float h)
        {
            ThemePanel(c,parent,name,x,y,x+w,y+h,UiInputEdge);
            c.Add(new CuiPanel{Image={Color=UiInput},RectTransform={AnchorMin="0 0",AnchorMax="1 1",OffsetMin="1 1",OffsetMax="-1 -1"}},name,name+".Fill");
        }
        private static void ThemeHeader(CuiElementContainer c,string root,float bottom)
        {
            ThemePanel(c,root,root+".Theme.Header",0f,bottom,1f,1f,UiHeader);
            ThemePanel(c,root,root+".Theme.Accent",.012f,bottom+.012f,.016f,.982f,UiPrimary);
            ThemePanel(c,root,root+".Theme.Divider",0f,bottom,1f,bottom+.002f,UiBorder);
        }
        private static bool ThemeSection(string text)
        {
            return text!=null&&(text.StartsWith("01   ",StringComparison.Ordinal)||text.StartsWith("02   ",StringComparison.Ordinal)||text.StartsWith("03   ",StringComparison.Ordinal)||text=="TRANSFORM");
        }
        private static string EditorButtonColor(Editor e,string cmd,bool active)
        {
            if(cmd=="clear"||cmd=="discard"||cmd=="draft delete"&&e.ConfirmDeleteDraft||cmd=="close"&&e.ConfirmClose)return UiDanger;
            if(cmd=="undo"||cmd=="redo"||cmd=="discardactive"||cmd=="draft delete"||cmd.StartsWith("layerdel ",StringComparison.Ordinal))return UiSecondary;
            if(cmd=="apply"&&active)return UiPrimary;
            if(cmd=="load"||cmd=="preview"||cmd=="layerkeep"&&active)return UiSelected;
            return active?UiSelected:UiSecondary;
        }
        private static string ModerationButtonColor(ModerationUi ui,string cmd,bool danger)
        {
            if(danger&&cmd!="unban")return UiDanger;
            if(cmd=="filter "+ui.Filter||cmd=="mode "+ui.Mode||cmd=="select "+ui.Target.ToString(CultureInfo.InvariantCulture))return UiSelected;
            if(cmd=="edit"||cmd.StartsWith("set ",StringComparison.Ordinal))return UiPrimary;
            if(cmd=="library"||cmd=="inspect"||cmd=="restore")return UiSelected;
            return UiSecondary;
        }
        private static string LibraryButtonColor(string cmd,bool danger,bool active)
        {
            if(danger&&cmd!="release")return UiDanger;
            if(cmd=="save"||cmd=="restore"||cmd.StartsWith("wear ",StringComparison.Ordinal)||cmd.StartsWith("version ",StringComparison.Ordinal))return UiPrimary;
            if(cmd.StartsWith("preview ",StringComparison.Ordinal))return UiSelected;
            return active?UiSelected:UiSecondary;
        }

        private void ModLabel(CuiElementContainer c,string text,float x,float y,float w,float h,int size=14)
        {
            c.Add(new CuiLabel{Text={Text=ThemeLabelText(text),FontSize=size,Align=TextAnchor.MiddleLeft,Color=ThemeSection(text)?UiAccent:size<=12?UiMuted:UiText},RectTransform={AnchorMin=A(x,y),AnchorMax=A(x+w,y+h)}},ModRoot);
        }
        private void ModButton(CuiElementContainer c,ModerationUi ui,string label,string command,float x,float y,float w,float h,bool danger=false)
        {
            ThemeButton(c,ModRoot,label,ModCmd(ui,command),ModerationButtonColor(ui,command,danger),x,y,w,h,command.StartsWith("select ",StringComparison.Ordinal));
        }
        private void ModInput(CuiElementContainer c,ModerationUi ui,string field,string value,float y)
        {
            string name=ModRoot+"."+field;
            ThemeInput(c,ModRoot,name,.42f,y,.53f,.052f);
            c.Add(new CuiElement{Parent=name,Components={new CuiInputFieldComponent{Text=value,Command=ModCmd(ui,field),CharsLimit=2048,FontSize=13,Align=TextAnchor.MiddleLeft,Color=UiText,NeedsKeyboard=true},new CuiRectTransformComponent{AnchorMin="0.02 0",AnchorMax="0.98 1"}}});
        }
        private static string SafeDisplay(string name)
        {
            name=(name??"Unknown").Replace("<","").Replace(">","").Replace("\n"," ").Replace("\r"," ");
            return name.Length>28?name.Substring(0,28):name;
        }
        private void DrawModeration(BasePlayer actor,ModerationUi ui)
        {
            if(!CanModerate(actor)||actor==null)return;
            ui.Token=Guid.NewGuid().ToString("N");
            CuiHelper.DestroyUi(actor,ModRoot);
            var c=new CuiElementContainer();
            c.Add(new CuiPanel{Image={Color=UiBackground},RectTransform={AnchorMin="0.10 0.10",AnchorMax="0.90 0.90"},CursorEnabled=true,KeyboardEnabled=true},"Overlay",ModRoot);
            ThemeBackdrop(c,ModRoot,.10f,.10f,.90f,.90f);
            ThemeHeader(c,ModRoot,.897f);
            ThemeCard(c,ModRoot,ModRoot+".Theme.Players",.020f,.11f,.400f,.893f);
            ThemeCard(c,ModRoot,ModRoot+".Theme.Target",.410f,.59f,.970f,.893f);
            ThemeCard(c,ModRoot,ModRoot+".Theme.Import",.410f,.192f,.970f,.58f);
            ThemeCard(c,ModRoot,ModRoot+".Theme.Actions",.410f,.025f,.970f,.187f);
            ModLabel(c,ThemeTitle("MODERATION"),.035f,.91f,.77f,.065f,20);
            ModButton(c,ui,"CLOSE","close",.86f,.92f,.10f,.05f);
            var allPlayers=ModerationPlayers();var players=new List<BasePlayer>();
            foreach(var p in allPlayers)
            {
                if(ui.Filter=="online"&&!p.IsConnected||ui.Filter=="sleeping"&&p.IsConnected)continue;
                if(ui.Search.Length>0&&(p.displayName??"").IndexOf(ui.Search,StringComparison.OrdinalIgnoreCase)<0&&p.UserIDString.IndexOf(ui.Search,StringComparison.Ordinal)<0)continue;
                players.Add(p);
            }
            int maxPage=Math.Max(0,(players.Count-1)/10);ui.Page=Math.Max(0,Math.Min(maxPage,ui.Page));
            ModLabel(c,"01   SEARCH USERNAME / STEAMID",.035f,.85f,.35f,.035f,13);
            ThemeInput(c,ModRoot,"TSA.ModSearch",.035f,.803f,.35f,.042f);
            c.Add(new CuiElement{Parent="TSA.ModSearch",Components={new CuiInputFieldComponent{Text=ui.Search,Command=ModCmd(ui,"search"),CharsLimit=64,FontSize=13,Align=TextAnchor.MiddleLeft,Color=UiText,NeedsKeyboard=true},new CuiRectTransformComponent{AnchorMin="0.02 0",AnchorMax="0.98 1"}}});
            ModButton(c,ui,"ALL","filter all",.035f,.754f,.108f,.04f);
            ModButton(c,ui,"ONLINE","filter online",.15f,.754f,.108f,.04f);
            ModButton(c,ui,"SLEEPING","filter sleeping",.265f,.754f,.12f,.04f);
            for(int i=0;i<10&&ui.Page*10+i<players.Count;i++)
            {
                var p=players[ui.Page*10+i];
                ModButton(c,ui,(p.userID==ui.Target?"* ":"")+SafeDisplay(p.displayName)+(p.IsConnected?"":" [sleeping]"),"select "+p.userID,.035f,.705f-i*.053f,.35f,.046f);
            }
            if(maxPage>0)
            {
                ModButton(c,ui,"<","prev",.035f,.13f,.085f,.05f);
                ModLabel(c,(ui.Page+1)+" / "+(maxPage+1),.14f,.13f,.14f,.05f);
                ModButton(c,ui,">","next",.30f,.13f,.085f,.05f);
            }
            BasePlayer target=null;foreach(var p in allPlayers)if(p.userID==ui.Target){target=p;break;}
            if(target!=null)
            {
                ModLabel(c,SafeDisplay(target.displayName)+" / "+target.userID,.42f,.83f,.53f,.055f,16);
                ModLabel(c,"Head tattoos: "+(target.tattooHeadCrc==0?"None":"Present")+"    Body tattoos: "+(target.tattooBodyCrc==0?"None":"Present"),.42f,.775f,.53f,.05f);
                ModLabel(c,"Import ban: "+ImportBanned(target.userID)+"    Backup: "+File.Exists(BackupPath(target.userID)),.42f,.73f,.53f,.045f);
                ModButton(c,ui,"CLEAR HEAD","clear head",.42f,.665f,.17f,.052f,true);
                ModButton(c,ui,"CLEAR BODY","clear body",.60f,.665f,.17f,.052f,true);
                ModButton(c,ui,"CLEAR BOTH","clear both",.78f,.665f,.17f,.052f,true);
                ModButton(c,ui,"RESTORE","restore",.42f,.603f,.17f,.052f);
                ModButton(c,ui,ImportBanned(target.userID)?"UNBAN":"BAN IMPORT",ImportBanned(target.userID)?"unban":"ban",.60f,.603f,.17f,.052f,true);
                ModButton(c,ui,"CANCEL JOB","cancel",.78f,.603f,.17f,.052f);
                ModLabel(c,"HEAD IMAGE URL (press Enter to save)",.42f,.535f,.53f,.038f);
                ModInput(c,ui,"headurl",ui.Head,.478f);
                ModLabel(c,"BODY IMAGE URL (press Enter to save)",.42f,.435f,.53f,.038f);
                ModInput(c,ui,"bodyurl",ui.Body,.378f);
                ModLabel(c,"Resize: "+ui.Mode,.42f,.332f,.53f,.04f);
                ModButton(c,ui,"FIT","mode fit",.42f,.28f,.17f,.05f);
                ModButton(c,ui,"STRETCH","mode stretch",.60f,.28f,.17f,.05f);
                ModButton(c,ui,"CROP","mode crop",.78f,.28f,.17f,.05f);
                ModButton(c,ui,"SET HEAD","set head",.42f,.205f,.17f,.055f);
                ModButton(c,ui,"SET BODY","set body",.60f,.205f,.17f,.055f);
                ModButton(c,ui,"SET BOTH","set both",.78f,.205f,.17f,.055f);
                ModButton(c,ui,"VISUAL EDITOR","edit",.42f,.13f,.22f,.052f);
                if(settings.EnableNative3D)ModButton(c,ui,"NATIVE 3D","native",.65f,.13f,.15f,.052f);
                ModButton(c,ui,"INSPECT","inspect",.81f,.13f,.14f,.052f);
                if(ui.Pending!=null&&Time.realtimeSinceStartup<=ui.PendingUntil)
                {
                    ModLabel(c,"Confirm "+ui.Pending[0]+" for selected player?",.42f,.085f,.53f,.04f,12);
                    ModButton(c,ui,"CONFIRM","confirm",.42f,.04f,.17f,.04f,true);
                    ModButton(c,ui,"CANCEL","dismiss",.60f,.04f,.17f,.04f);
                }
                else
                {
                    ui.Pending=null;
                    ModButton(c,ui,"BACKUPS","backups",.42f,.07f,.17f,.045f);
                    ModButton(c,ui,"TATTOO LIBRARY","library",.60f,.07f,.35f,.045f);
                }
            }
            else ModLabel(c,"Select a player on the left.",.42f,.75f,.53f,.07f,16);
            ModLabel(c,"Made by Snus",.035f,.045f,.35f,.035f,12);
            CuiHelper.AddUi(actor,c);
        }
        private void RequestModerationAction(BasePlayer actor,ModerationUi ui,string[] args)
        {
            if(!CanModerate(actor))return;
            if(!settings.ConfirmModerationActions){HandleAdmin(actor,args);return;}
            string error;var target=ResolveModerationPlayer(ui.Target.ToString(CultureInfo.InvariantCulture),out error);
            if(target==null){AdminReply(actor,error);return;}
            ui.Pending=args;ui.PendingTarget=ui.Target;ui.PendingHead=target.tattooHeadCrc;ui.PendingBody=target.tattooBodyCrc;ui.PendingUntil=Time.realtimeSinceStartup+30f;
        }
        private void ConfirmModerationAction(BasePlayer actor,ModerationUi ui)
        {
            var args=ui.Pending;ui.Pending=null;
            if(args==null||!CanModerate(actor)||ui.PendingTarget!=ui.Target||Time.realtimeSinceStartup>ui.PendingUntil)
            {AdminReply(actor,"Confirmation expired. Select the action again.");return;}
            string error;var target=ResolveModerationPlayer(ui.Target.ToString(CultureInfo.InvariantCulture),out error);
            if(target==null||target.tattooHeadCrc!=ui.PendingHead||target.tattooBodyCrc!=ui.PendingBody)
            {AdminReply(actor,"Target or tattoo state changed. Inspect and select the action again.");return;}
            HandleAdmin(actor,args);
        }
        [ConsoleCommand("tsa.moderation")]
        private void ModerationInput(ConsoleSystem.Arg arg)
        {
            var actor=arg.Player();ModerationUi ui;
            if(actor==null||!CanModerate(actor)||!moderationUi.TryGetValue(actor.userID,out ui)||arg.GetString(0,"")!=ui.Token)return;
            ui.Last=Time.realtimeSinceStartup;
            string op=arg.GetString(1,""),v=arg.GetString(2,"");
            if(op=="close"){CloseModeration(actor);return;}
            if(op=="headurl"||op=="bodyurl")
            {if(v.Length<=2048){if(op=="headurl")ui.Head=v;else ui.Body=v;ui.Pending=null;}return;}
            if(op=="confirm"){ConfirmModerationAction(actor,ui);if(moderationUi.ContainsKey(actor.userID))DrawModeration(actor,ui);return;}
            ui.Pending=null;
            if(op=="dismiss"){DrawModeration(actor,ui);return;}
            if(op=="search")
            {
                var words=new List<string>();for(int i=2;i<(arg.Args?.Length??0);i++)words.Add(arg.GetString(i,""));
                string search=string.Join(" ",words.ToArray()).Trim();ui.Search=search.Length>64?search.Substring(0,64):search;ui.Page=0;ui.Target=0;
            }
            else if(op=="filter"&&(v=="all"||v=="online"||v=="sleeping")){ui.Filter=v;ui.Page=0;ui.Target=0;}
            else if(op=="prev")ui.Page--;
            else if(op=="next")ui.Page++;
            else if(op=="select")
            {
                ulong id;if(SteamId(v,out id)){ui.Target=id;ui.Head=ui.Body="";}
            }
            else if(op=="mode"){string mode;if(TryMode(v,out mode))ui.Mode=mode;}
            else if(ui.Target!=0)
            {
                string id=ui.Target.ToString(CultureInfo.InvariantCulture);
                if(op=="clear"&&(v=="head"||v=="body"||v=="both"))RequestModerationAction(actor,ui,new[]{op,id,v});
                else if(op=="restore"||op=="ban"||op=="unban")RequestModerationAction(actor,ui,new[]{op,id});
                else if(op=="edit"||op=="native"||op=="inspect"||op=="cancel"||op=="backups"||op=="library")HandleAdmin(actor,new[]{op,id});
                else if(op=="set"&&(v=="head"||v=="body"||v=="both"))
                {
                    if(v=="both")RequestModerationAction(actor,ui,new[]{op,id,v,ui.Head,ui.Body,ui.Mode});
                    else RequestModerationAction(actor,ui,new[]{op,id,v,v=="head"?ui.Head:ui.Body,ui.Mode});
                }
            }
            if(moderationUi.ContainsKey(actor.userID))DrawModeration(actor,ui);
        }

        private bool Allowed(BasePlayer p)
        {
            return !stopping && PersonalPermission(p) && !RemoteLocked(p.userID) && !NativeBusy(p.userID);
        }

        private bool Ready(BasePlayer p)
        {
            if (!Allowed(p)) return false;
            if (p.net == null || FileStorage.server == null || p.IsDead() || p.HasTattooArtist())
            {
                ChatReply(p, "Tattoo unavailable: leave the tattoo editor and be alive and connected.");
                return false;
            }
            return true;
        }

        [ChatCommand("tsil")]
        private void ChatImport(BasePlayer p, string cmd, string[] args) { Handle(p, args); }

        [ChatCommand("tattoo")]
        private void ChatNative(BasePlayer p,string cmd,string[] args)
        {
            if(p==null||!p.IsConnected||stopping)return;
            if(args!=null&&args.Length!=0){ChatReply(p,"Usage: /tattoo (own native editor)");return;}
            StartNativeEditor(p,p,false);
        }

        [ConsoleCommand("tattoosignartist.import")]
        private void ConsoleImport(ConsoleSystem.Arg arg)
        {
            BasePlayer p = arg.Player();
            if (p == null) { Puts("Run from an authorized player's F1 console; for moderation use tattoosignartist.admin."); return; }
            var args = new string[arg.Args?.Length ?? 0];
            for (int i = 0; i < args.Length; i++)
                args[i] = arg.GetString(i, string.Empty);
            Handle(p, args);
        }

        // Read-only diagnostic: never changes character appearance, tattoos, or model assets.
        private static string AppearanceNumber(float value)
        {
            return value.ToString("R",CultureInfo.InvariantCulture);
        }
        private void AppearanceDiagnostics(BasePlayer p,string[] args)
        {
            if(p==null||!p.IsConnected||stopping)return;
            if(args==null||args.Length!=1){ChatReply(p,"Usage: /tsil appearance");return;}
            try
            {
                Rust.CharacterAppearance active=p.Appearance;
                Rust.CharacterAppearance requested=p.RequestedAppearance;
                ChatReply(p,"Appearance diagnostics v0.10.11 | native resolved gender: "+(p.IsFemale?"female":"male")+
                    " | active empty: "+active.IsEmpty+" | requested empty: "+requested.IsEmpty);
                ChatReply(p,"Active native appearance: version="+active.version+"; gender="+active.gender+
                    "; skinTone="+AppearanceNumber(active.skinTone)+"; face="+AppearanceNumber(active.face)+
                    "; faceVariant="+AppearanceNumber(active.faceVariant));
                ChatReply(p,"Active hair/eyes: headHair="+AppearanceNumber(active.headHair)+
                    "; facialHair="+AppearanceNumber(active.facialHair)+"; eyebrows="+AppearanceNumber(active.eyebrows)+
                    "; hairDye="+AppearanceNumber(active.hairDye)+"; eyeColour="+AppearanceNumber(active.eyeColour)+
                    "; cosmetics count="+(active.cosmetics==null?0:active.cosmetics.Length));
                // The native legacy API takes a UInt32; use the low 32 bits of SteamID64.
                // This is a comparison candidate until verified against the actual client renderer.
                uint seed=unchecked((uint)(ulong)p.userID);
                int skinType;
                float skinColor,skinNumber,meshNumber,hairNumber,dyeNumber,meshSubNumber,eyeNumber;
                BasePlayer.GetPlayerRandomBodyDetails(seed,out skinType,out skinColor,out skinNumber,
                    out meshNumber,out hairNumber,out dyeNumber,out meshSubNumber,out eyeNumber);
                ChatReply(p,"Legacy candidate (low32 seed="+seed.ToString(CultureInfo.InvariantCulture)+
                    "): skinType="+skinType+"; skinColor="+AppearanceNumber(skinColor)+
                    "; skinNumber="+AppearanceNumber(skinNumber)+"; meshNumber="+AppearanceNumber(meshNumber));
                ChatReply(p,"Legacy candidate continued: hairNumber="+AppearanceNumber(hairNumber)+
                    "; dyeNumber="+AppearanceNumber(dyeNumber)+"; meshSubNumber="+AppearanceNumber(meshSubNumber)+
                    "; eyeNumber="+AppearanceNumber(eyeNumber)+". Orbit previews use representative geometry; exact appearance reconstruction is not yet available.");
            }
            catch(Exception ex)
            {
                ChatReply(p,"Character appearance diagnostics failed: "+ex.GetBaseException().Message);
            }
        }

        private void Handle(BasePlayer p, string[] args)
        {
            if (args != null && args.Length > 0 && args[0].Equals("admin", StringComparison.OrdinalIgnoreCase))
            { var adminArgs = new string[args.Length-1]; Array.Copy(args,1,adminArgs,0,adminArgs.Length); HandleAdmin(p, adminArgs); return; }
            if(p!=null&&args!=null&&args.Length>0&&args[0].Equals("library",StringComparison.OrdinalIgnoreCase))
            {var libraryArgs=new string[args.Length-1];Array.Copy(args,1,libraryArgs,0,libraryArgs.Length);HandleLibrary(p,libraryArgs);return;}
            // Route native-only commands before the custom-import permission gate.
            if(p!=null&&args!=null&&args.Length>0&&args[0].Equals("native",StringComparison.OrdinalIgnoreCase))
            {
                if(args.Length==1)StartNativeEditor(p,p,false);
                else if(args.Length==2&&args[1].Equals("status",StringComparison.OrdinalIgnoreCase))NativeStatus(p);
                else ChatReply(p,"Usage: /tsil native | /tsil native status");
                return;
            }
            if(p!=null&&(args==null||args.Length==0||(args.Length==1&&args[0].Equals("help",StringComparison.OrdinalIgnoreCase)))
                &&(NativePermission(p)||LibraryPermission(p))&&!PersonalPermission(p))
            {
                ChatReply(p,"TattooSignArtist 0.10.11: /tattoo or /tsil native opens your own native Rust tattoo editor. /tsil native status shows session status. Native mode is "+(settings.EnableNative3D?"enabled":"disabled")+". /tsil library opens saved tattoos with "+LibraryPerm+". Custom image importing requires "+Perm+".");
                return;
            }
            if (!Allowed(p))
            {
                if(p!=null)ChatReply(p,NativeBusy(p.userID)?"Finish or discard the active Native 3D session first.":RemoteLocked(p.userID)?"Your tattoo is being edited by a moderator. Personal imports are temporarily locked.":ImportBanned(p.userID)?"TattooSignArtist: personal imports are restricted.":"TattooSignArtist: personal imports require tattoosignartist.use or the configured Rust admin exemption.");
                return;
            }
            string mode = args == null || args.Length == 0 ? "help" : args[0].ToLowerInvariant();
            if (mode == "appearance") { AppearanceDiagnostics(p,args); return; }
            if (mode == "perf" || mode == "cache" || mode == "benchmark") { PerformanceCommand(p,args); return; }
            if (mode == "debug" && !CanModerate(p)) { ChatReply(p, "Server diagnostics require "+AdminPerm+"."); return; }
            if (mode == "gui" || mode == "editor") { OpenEditor(p); return; }
            if (mode == "region") { ConfigureRegion(p, args); return; }
            if (mode == "help")
            {
                ChatReply(p,
                    "TattooSignArtist 0.10.11\n" +
                    "/tsil library (saved tattoos) | /tsil gui (Creative Studio) | /tattoo or /tsil native (separate native permission) | /tsil native status | /tsil region list | /tsil admin help\n" +
                    "/tsil head <image URL> [fit|stretch|crop] [transparent|#RRGGBB]\n" +
                    "/tsil body <image URL> [fit|stretch|crop] [transparent|#RRGGBB]\n" +
                    "/tsil both <head URL> <body URL> [mode] [background]\n" +
                    "/tsil clear head|body|both\n" +
                    "/tsil cancel | status | debug | appearance | perf | benchmark | cache [clear|warm]\n" +
                    "Single-region imports preserve the other region. Public HTTPS image URLs and HTTPS redirects supported. " +
                    "Head 512x512; body 2048x1024. Defaults: " + settings.ResizeMode + ", " + settings.BackgroundColor + ".");
                return;
            }
            if (mode == "status" || mode == "debug")
            {
                ChatReply(p, "v0.10.11; resize=" + settings.ResizeMode + "; background=" + settings.BackgroundColor + "; auto-resize=" + settings.AutoResizeImages + "; active imports: " + jobs.Count + "/" + settings.MaxConcurrentImports + "; yours: " + jobs.ContainsKey(p.userID) + "; head CRC: " + p.tattooHeadCrc + "; body CRC: " + p.tattooBodyCrc);
                if (mode == "debug")
                    Puts("Native API: " + typeof(BasePlayer).Assembly.FullName + "; player=" + p.UserIDString + "; head CRC=" + p.tattooHeadCrc + "; body CRC=" + p.tattooBodyCrc + "; tattoo editor=" + p.HasTattooArtist());
                return;
            }
            if (mode == "cancel")
            {
                Job job;
                if (!jobs.TryGetValue(p.userID, out job)) { ChatReply(p, "No active import."); return; }
                Cancel(job); ChatReply(p, "Import cancelled."); return;
            }
            if (!Ready(p)) return;
            if (jobs.ContainsKey(p.userID)) { ChatReply(p, "An import is already active."); return; }

            bool clear = mode == "clear";
            Uri head = null, body = null;
            bool changeHead = false, changeBody = false;
            int optionStart = 0;
            string resizeMode = settings.ResizeMode;
            Color32 background;
            TryBackground(settings.BackgroundColor, out background);
            if (clear && args.Length == 2)
            {
                string part = args[1].ToLowerInvariant();
                changeHead = part == "head" || part == "both";
                changeBody = part == "body" || part == "both";
                if (!changeHead && !changeBody) { ChatReply(p, "Usage: /tsil clear head|body|both"); return; }
            }
            else if (mode == "both" && args.Length >= 3)
            {
                if (!TryUrl(args[1], out head) || !TryUrl(args[2], out body)) { BadUrl(p); return; }
                changeHead = changeBody = true; optionStart = 3;
            }
            else if ((mode == "head" || mode == "body") && args.Length >= 2)
            {
                Uri uri;
                if (!TryUrl(args[1], out uri)) { BadUrl(p); return; }
                if (mode == "head") { head = uri; changeHead = true; }
                else { body = uri; changeBody = true; }
                optionStart = 2;
            }
            else { ChatReply(p, "Invalid usage. /tsil help"); return; }

            if (!clear)
            {
                bool seenMode = false, seenBackground = false;
                for (int i = optionStart; i < args.Length; i++)
                {
                    string opt = args[i];
                    string parsedMode;
                    Color32 parsedBackground;
                    if (opt.Equals("replace", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seenMode && TryMode(opt, out parsedMode)) { resizeMode = parsedMode; seenMode = true; }
                    else if (!seenBackground && TryBackground(opt, out parsedBackground)) { background = parsedBackground; seenBackground = true; }
                    else { ChatReply(p, "Invalid or duplicate option: " + opt + ". Use fit, stretch, crop, transparent or #RRGGBB."); return; }
                }
            }
            if (!clear && jobs.Count >= settings.MaxConcurrentImports) { ChatReply(p, "Server import limit reached. Try again later."); return; }
            float now = Time.realtimeSinceStartup, last;
            if (cooldown.TryGetValue(p.userID, out last) && now - last < settings.CooldownSeconds) { ChatReply(p, "Import cooldown is active."); return; }
            cooldown[p.userID] = now;WakePump(cooldownPump);
            if (clear) { Apply(p, changeHead ? Empty : null, changeBody ? Empty : null); return; }

            var task = new Job { ResizeMode = resizeMode, Background = background };
            jobs[p.userID] = task;
            ChatReply(p, "Downloading image texture(s)...");
            try { task.Routine = ServerMgr.Instance.StartCoroutine(Import(p, p.userID, task, head, body)); }
            catch (Exception ex)
            {
                jobs.Remove(p.userID);
                DisposeRequest(task);
                PrintWarning("Could not start import: " + ex.Message);
                ChatReply(p, "Could not start import.");
            }
        }

        private bool TryUrl(string input, out Uri uri)
        {
            return Uri.TryCreate(input, UriKind.Absolute, out uri) && IsHttpsUrl(uri);
        }

        private bool IsHttpsUrl(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.Port <= 0 || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            if (uri.HostNameType != UriHostNameType.Dns && uri.HostNameType != UriHostNameType.IPv4 && uri.HostNameType != UriHostNameType.IPv6) return false;
            string host = uri.IdnHost.TrimEnd('.');
            return !string.IsNullOrEmpty(host) && (settings.AllowAllHttpsHosts || allowedHosts.Contains(host));
        }

        private void BadUrl(BasePlayer p)
        {
            ChatReply(p, "Use a public HTTPS URL that returns an image file. HTTP and URLs containing credentials are not supported.");
        }

        private static bool IsPublicAddress(IPAddress address)
        {
            if (address == null || IPAddress.IsLoopback(address)) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            byte[] b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 ||
                    (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||
                    (b[0] == 169 && b[1] == 254) ||
                    (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                    (b[0] == 192 && (b[1] == 168 || (b[1] == 0 && (b[2] == 0 || b[2] == 2)) || (b[1] == 88 && b[2] == 99))) ||
                    (b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100))) ||
                    (b[0] == 203 && b[1] == 0 && b[2] == 113));
            }
            if (address.AddressFamily != AddressFamily.InterNetworkV6 || (b[0] & 0xe0) != 0x20) return false;
            return !(b[0] == 0x20 && b[1] == 0x01 && (b[2] < 2 || (b[2] == 0x0d && b[3] == 0xb8))) &&
                !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x3f && b[1] == 0xff);
        }

        private static bool PublicAddresses(IPAddress[] addresses)
        {
            if (addresses == null || addresses.Length == 0) return false;
            foreach (IPAddress address in addresses) if (!IsPublicAddress(address)) return false;
            return true;
        }

        private static bool IsRedirect(long status)
        {
            return status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
        }

        private static int NativeLimit(int region)
        {
            return 29 + (region == 0 ? 512 * 512 * 4 : 2048 * 1024 * 4);
        }
        private int DownloadLimit(int region) { return settings.MaxDownloadBytes; }

        private IEnumerator Import(BasePlayer p, ulong id, Job job, Uri head, Uri body)
        {
            byte[][] images = new byte[2][];
            try
            {
                Uri[] urls = { head, body };
                for (int i = 0; i < 2; i++)
                {
                    if (urls[i] == null) continue;
                    if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                    string error = null;
                    string info = null;
                    byte[] raw = null;
                    string contentType = null;
                    Uri current = urls[i];
                    int redirects = 0;
                    float deadline = Time.realtimeSinceStartup + settings.TimeoutSeconds;
                    while (true)
                    {
                        if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                        if (Time.realtimeSinceStartup >= deadline) { error = "Download timed out."; break; }
                        if (!IsHttpsUrl(current)) { error = "Redirect destination is not an allowed HTTPS URL."; break; }

                        string host = current.IdnHost.Trim('[', ']').TrimEnd('.');
                        IPAddress literal;
                        if (IPAddress.TryParse(host, out literal))
                        {
                            if (!IsPublicAddress(literal)) { error = "Non-public network destinations are blocked."; break; }
                        }
                        else
                        {
                            Task<IPAddress[]> lookup = null;
                            try { lookup = Dns.GetHostAddressesAsync(host); }
                            catch (Exception) { error = "Could not resolve image host."; }
                            if (lookup == null) break;
                            lookup.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                            while (!lookup.IsCompleted)
                            {
                                if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                                if (Time.realtimeSinceStartup >= deadline) break;
                                yield return null;
                            }
                            if (!lookup.IsCompleted) { error = "DNS lookup timed out."; break; }
                            if (lookup.IsFaulted || lookup.IsCanceled) { error = "Could not resolve image host."; break; }
                            if (!PublicAddresses(lookup.Result)) { error = "Host resolves to a non-public network address."; break; }
                        }

                        UnityWebRequestAsyncOperation op = null;
                        try
                        {
                            job.Handler = new BoundedDownload(DownloadLimit(i));
                            job.Request = new UnityWebRequest(current.AbsoluteUri, "GET");
                            job.Request.downloadHandler = job.Handler;
                            job.Request.redirectLimit = 0;
                            job.Request.timeout = Math.Max(1, (int)Math.Ceiling(deadline - Time.realtimeSinceStartup));
                            job.Request.SetRequestHeader("Accept", "image/png, image/jpeg, image/*;q=0.9, */*;q=0.1");
                            op = job.Request.SendWebRequest();
                        }
                        catch (Exception ex) { error = "Cannot start download: " + ex.Message; }
                        if (op == null) { DisposeRequest(job); break; }

                        while (!op.isDone)
                        {
                            if (job.Cancelled || !ImportAllowed(p, job)) { Cancel(job); yield break; }
                            if (Time.realtimeSinceStartup >= deadline)
                            {
                                job.Request.Abort();
                                error = "Download timed out.";
                                break;
                            }
                            if(job.Editor!=null&&Time.realtimeSinceStartup-job.Editor.LastProgress>=.5f)
                            {
                                var edit=job.Editor;edit.LastProgress=Time.realtimeSinceStartup;edit.Last=edit.LastProgress;
                                float fraction=job.Request.downloadProgress;string percent=fraction>=0&&fraction<=1?Math.Round(fraction*100)+"% | ":"";
                                edit.Message="Downloading: "+percent+(job.Request.downloadedBytes/1024)+" KiB";
                                UpdateEditorStatus(p,edit);
                            }
                            yield return null;
                        }
                        if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                        if (error != null) { DisposeRequest(job); break; }

                        long status = job.Request.responseCode;
                        if (IsRedirect(status))
                        {
                            string location = job.Request.GetResponseHeader("Location");
                            DisposeRequest(job);
                            Uri next;
                            if (redirects >= settings.MaxRedirects) { error = "Too many HTTPS redirects."; break; }
                            if (string.IsNullOrWhiteSpace(location) || !Uri.TryCreate(current, location, out next) || !IsHttpsUrl(next))
                            { error = "Invalid or non-HTTPS redirect destination."; break; }
                            redirects++;
                            current = next;
                            continue;
                        }

                        if (job.Handler.TooLarge) error = "Image exceeds the configured download limit of " + settings.MaxDownloadBytes + " bytes.";
                        else if (job.Request.result != UnityWebRequest.Result.Success || status != 200) error = "HTTP " + status + " (" + job.Request.result + ")";
                        else
                        {
                            contentType = job.Request.GetResponseHeader("Content-Type");
                            raw = job.Handler.ReadBytes();
                        }
                        DisposeRequest(job);
                        break;
                    }
                    if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                    if (raw != null && job.Editor != null)
                    {
                        LoadEditorSource(p, job.Editor, raw);
                        yield break;
                    }
                    if (raw != null)
                    {
                        ImageWork work = PrepareImage(raw, i, job, contentType);
                        raw = null;
                        if (work.Task != null)
                        {
                            while (!work.Task.IsCompleted)
                            {
                                if (!ImportAllowed(p, job)) job.Cancelled = true;
                                yield return null;
                            }
                            if (job.Cancelled || !ImportAllowed(p, job)) yield break;
                            FinishImage(work, i);
                        }
                        images[i] = work.Png;
                        info = work.Info;
                        error = work.Error;
                    }

                    if (images[i] == null)
                    {
                        if (job.Editor != null) job.Editor.Message = "Import failed: " + (error ?? "download failed");
                        ImportReply(p, job, "Import failed: " + (error ?? "download failed"));
                        yield break;
                    }
                    if (!string.IsNullOrEmpty(info)) ImportReply(p, job, info);
                    yield return null;
                }

                if (!job.Cancelled && ImportAllowed(p, job))
                {
                    if (job.Admin) AdminApply(job.Actor, p, images[0], images[1], "set", job.BaseHead, job.BaseBody);
                    else Apply(p, images[0], images[1]);
                }
            }
            finally
            {
                DisposeRequest(job);
                jobs.Remove(id);
                if (job.Admin && job.Cancelled) ImportReply(p, job, "Administrative import cancelled.");
                if (job.Editor != null && editors.ContainsKey(id) && editors[id] == job.Editor)
                { job.Editor.Busy = false; if (job.Cancelled) job.Editor.Message = "Import cancelled. Previous source retained."; if (ImportAllowed(p, job)) { DrawEditor(p, job.Editor); if(!job.Cancelled)ScheduleVisualPreview(p,job.Editor); } }
            }
        }

        private static bool TryMode(string input, out string mode)
        {
            mode = (input ?? "").Trim().ToLowerInvariant();
            if (mode == "crop-to-fill" || mode == "fill") mode = "crop";
            return mode == "fit" || mode == "stretch" || mode == "crop";
        }

        private static bool TryBackground(string input, out Color32 color)
        {
            color = new Color32(0, 0, 0, 0);
            string value = (input ?? "").Trim();
            if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return true;
            if (value.Length != 7 || value[0] != '#') return false;
            uint rgb;
            if (!uint.TryParse(value.Substring(1), System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out rgb)) return false;
            color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            return true;
        }

        private sealed class ImageWork
        {
            public Task<byte[]> Task;
            public byte[] Png;
            public string Info, Error, Source;
        }

        // Header preflight before Unity allocates any decoded texture. No graphics device needed.
        private static bool InspectImage(byte[] b, out string format, out int width, out int height, out string error)
        {
            width = height = 0; error = null; format = "unknown";
            if (LooksLikePng(b))
            {
                format = "PNG";
                if (b.Length < 33 || Read32(b, 8) != 13 || Read32(b, 12) != 0x49484452)
                { error = "Invalid PNG header."; return false; }
                uint w = Read32(b, 16), h = Read32(b, 20);
                if (w > int.MaxValue || h > int.MaxValue || w == 0 || h == 0)
                { error = "Invalid PNG dimensions: " + w + "x" + h + "."; return false; }
                width = (int)w; height = (int)h;
                int offset = 8, count = 0; bool idat = false;
                while (offset <= b.Length - 12)
                {
                    uint size = Read32(b, offset), type = Read32(b, offset + 4);
                    if (++count > 8192 || size > (uint)(b.Length - offset - 12)) break;
                    if (type == 0x6163544c || type == 0x6663544c || type == 0x66644154)
                    { error = "Animated PNG is unsupported."; return false; }
                    if (type == 0x49484452 && offset != 8) break;
                    if (Crc(b, offset + 4, (int)size + 4) != Read32(b, offset + 8 + (int)size))
                    { error = "PNG chunk CRC mismatch."; return false; }
                    if (type == 0x49444154) idat = true;
                    offset += (int)size + 12;
                    if (type == 0x49454e44 && size == 0 && offset == b.Length && idat) return true;
                }
                error = "Malformed or truncated PNG."; return false;
            }
            if (b != null && b.Length >= 2 && b[0] == 255 && b[1] == 216)
            {
                format = "JPEG";
                int p = 2;
                while (p < b.Length)
                {
                    if (b[p++] != 255) break;
                    while (p < b.Length && b[p] == 255) p++;
                    if (p >= b.Length) break;
                    int marker = b[p++];
                    if (marker == 0xd9 || marker == 0xda || marker == 0) break;
                    if (marker == 1 || (marker >= 0xd0 && marker <= 0xd7)) continue;
                    if (p > b.Length - 2) break;
                    int len = (b[p] << 8) | b[p + 1];
                    if (len < 2 || len > b.Length - p) break;
                    bool sof = marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc;
                    if (sof)
                    {
                        if (len < 8) break;
                        height = (b[p + 3] << 8) | b[p + 4];
                        width = (b[p + 5] << 8) | b[p + 6];
                        if (width > 0 && height > 0) return true;
                        break;
                    }
                    p += len;
                }
                error = "Malformed JPEG or missing frame dimensions."; return false;
            }
            if (b != null && b.Length >= 12 && Read32(b, 0) == 0x52494646 && Read32(b, 8) == 0x57454250)
            {
                format = "WebP";
                if (b.Length >= 30 && Read32(b, 12) == 0x56503858) // VP8X
                { width = 1 + b[24] + (b[25] << 8) + (b[26] << 16); height = 1 + b[27] + (b[28] << 8) + (b[29] << 16); }
                else if (b.Length >= 25 && Read32(b, 12) == 0x5650384c && b[20] == 0x2f) // VP8L
                { width = 1 + b[21] + ((b[22] & 63) << 8); height = 1 + (b[22] >> 6) + (b[23] << 2) + ((b[24] & 15) << 10); }
                else if (b.Length >= 30 && Read32(b, 12) == 0x56503820 && b[23] == 0x9d && b[24] == 1 && b[25] == 0x2a) // VP8
                { width = (b[26] | (b[27] << 8)) & 16383; height = (b[28] | (b[29] << 8)) & 16383; }
            }
            else if (b != null && b.Length >= 10 && Read32(b, 0) == 0x47494638)
            { format = "GIF"; width = b[6] | (b[7] << 8); height = b[8] | (b[9] << 8); }
            else if (b != null && b.Length >= 2 && b[0] == 66 && b[1] == 77) format = "BMP";
            else if (b != null && b.Length >= 12 && Read32(b, 4) == 0x66747970) format = "ISO BMFF (AVIF/HEIF or video)";
            error = "Unsupported image format. Use a direct static PNG or JPEG URL (not a share page).";
            return false;
        }

        private ImageWork PrepareImage(byte[] raw, int region, Job job, string contentType)
        {
            var work = new ImageWork();
            int tw = region == 0 ? 512 : 2048, th = region == 0 ? 512 : 1024;
            string format, error; int w, h;
            bool inspected = InspectImage(raw, out format, out w, out h, out error);
            // Do not echo signed URLs or arbitrary response headers into chat.
            string mime = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (format == "unknown" && (mime == "text/html" || mime == "application/xhtml+xml")) format = "HTML";
            work.Source = format + (w > 0 && h > 0 ? " " + w + "x" + h : " (size unknown)");
            if (!inspected) { work.Error = work.Source + ": " + error; return work; }
            if (format == "JPEG" && !settings.AllowJpegInput)
            { work.Error = work.Source + ": JPEG disabled by configuration."; return work; }
            if (w > settings.MaxImageDimension || h > settings.MaxImageDimension || (long)w * h > settings.MaxSourcePixels)
            { work.Error = work.Source + ": exceeds source limits (" + settings.MaxImageDimension + " px per side, " + settings.MaxSourcePixels + " pixels total)."; return work; }
            if (!settings.AutoResizeImages && (w != tw || h != th))
            { work.Error = work.Source + ": resizing disabled; expected " + tw + "x" + th + "."; return work; }
            // Preserve original bytes only for exact native textures with no background override.
            if (format == "PNG" && w == tw && h == th && job.Background.a == 0 && ValidateNativePng(raw, region, out error))
            { work.Png = raw; work.Info = work.Source + " -> native PNG (no resize needed)."; return work; }
            Texture2D source = null;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(raw, false))
                { work.Error = work.Source + ": Unity could not decode the image."; return work; }
                if (source.width != w || source.height != h)
                { work.Error = work.Source + ": decoded size differs from header."; return work; }
                Color32[] pixels = source.GetPixels32();
                if (pixels == null || pixels.Length != w * h)
                { work.Error = work.Source + ": unexpected decoded pixel count."; return work; }
                string mode = job.ResizeMode;
                Color32 bg = job.Background;
                work.Info = work.Source + " -> PNG " + tw + "x" + th + " (" + mode + ", " +
                    (bg.a == 0 ? "transparent" : "#" + bg.r.ToString("X2") + bg.g.ToString("X2") + bg.b.ToString("X2")) + ").";
                // Only managed pixel operations run on the worker; Unity objects stay on the main thread.
                work.Task = Task.Run(() => {var scaled=ResizePixels(pixels,w,h,tw,th,mode,bg,job);if(scaled==null||job.Cancelled)return null;var encoded=EncodeManagedPng(scaled,tw,th,job);if(encoded!=null&&encoded.Length>NativeLimit(region)&&!job.Cancelled)encoded=EncodeManagedPng(scaled,tw,th,job,true);return encoded;});
                work.Task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (Exception ex) { work.Error = work.Source + ": decode failed: " + ex.GetBaseException().Message; }
            finally { if (source != null) UnityEngine.Object.Destroy(source); }
            return work;
        }

        private void FinishImage(ImageWork work,int region)
        {
            try
            {
                byte[] encoded=work.Task.GetAwaiter().GetResult();
                if(encoded==null){work.Error="Resize cancelled.";return;}
                string reason;if(!ValidateNativePng(encoded,region,out reason)){work.Error=work.Source+": output PNG rejected: "+reason;return;}
                work.Png=encoded;
            }catch(Exception ex){work.Error=work.Source+": resize/encode failed: "+ex.GetBaseException().Message;}
        }

        private static int ClampIndex(int i, int length) { return Math.Max(0, Math.Min(length - 1, i)); }
        private static byte ToByte(float value) { return (byte)Math.Max(0, Math.Min(255, (int)(value + 0.5f))); }

        private static Color32[] ResizePixels(Color32[] source, int sw, int sh, int dw, int dh, string mode, Color32 bg, Job job)
        {
            var output = new Color32[dw * dh];
            double sx = (double)dw / sw, sy = (double)dh / sh;
            if (mode != "stretch") sx = sy = mode == "crop" ? Math.Max(sx, sy) : Math.Min(sx, sy);
            double left = (dw - sw * sx) * 0.5, bottom = (dh - sh * sy) * 0.5;
            if(sx<.75||sy<.75)
            {
                // Bounded area-like filtering of downscaled imports, in premultiplied alpha.
                // Preserve the original bilinear path for enlargement / near-native sizes.
                int nx=Math.Max(1,Math.Min(8,(int)Math.Ceiling(1.0/sx))),ny=Math.Max(1,Math.Min(8,(int)Math.Ceiling(1.0/sy)));
                float weight=1f/(nx*ny);
                for(int y=0;y<dh;y++)
                {
                    if(job.Cancelled)return null;
                    for(int x=0;x<dw;x++)
                    {
                        float aa=0,ar=0,ag=0,ab=0;
                        for(int iy=0;iy<ny;iy++)for(int ix=0;ix<nx;ix++)
                        {
                            double u=(x+(ix+.5)/nx-left)/sx,v=(y+(iy+.5)/ny-bottom)/sy;
                            SamplePremultiplied(source,sw,sh,u,sh-v,weight,ref aa,ref ar,ref ag,ref ab);
                        }
                        if(bg.a==255){float remain=Math.Max(0,255-aa);output[y*dw+x]=new Color32(ToByte((ar+remain*bg.r)/255f),ToByte((ag+remain*bg.g)/255f),ToByte((ab+remain*bg.b)/255f),255);}
                        else if(aa>=.5f)output[y*dw+x]=new Color32(ToByte(ar/aa),ToByte(ag/aa),ToByte(ab/aa),ToByte(aa));
                    }
                }
                return output;
            }
            // Pixel-center mapping keeps fit/crop centered and avoids a half-pixel shift.
            var x0 = new int[dw]; var x1 = new int[dw]; var fx = new float[dw]; var inside = new bool[dw];
            for (int x = 0; x < dw; x++)
            {
                double u = (x + 0.5 - left) / sx;
                inside[x] = u >= 0 && u < sw;
                double v = u - 0.5; int i = (int)Math.Floor(v);
                x0[x] = ClampIndex(i, sw); x1[x] = ClampIndex(i + 1, sw); fx[x] = (float)(v - i);
            }
            for (int y = 0; y < dh; y++)
            {
                if (job.Cancelled) return null;
                double u = (y + 0.5 - bottom) / sy;
                int row = y * dw;
                if (u < 0 || u >= sh)
                { for (int x = 0; x < dw; x++) output[row + x] = bg; continue; }
                double v = u - 0.5; int j = (int)Math.Floor(v);
                int r0 = ClampIndex(j, sh) * sw, r1 = ClampIndex(j + 1, sh) * sw;
                float fy = (float)(v - j);
                for (int x = 0; x < dw; x++)
                {
                    if (!inside[x]) { output[row + x] = bg; continue; }
                    Color32 a = source[r0 + x0[x]], b = source[r0 + x1[x]], c = source[r1 + x0[x]], d = source[r1 + x1[x]];
                    float f = fx[x];
                    // Interpolate premultiplied alpha to avoid dark/colored transparent-edge halos.
                    float wa = (1-f)*(1-fy)*a.a, wb = f*(1-fy)*b.a, wc = (1-f)*fy*c.a, wd = f*fy*d.a;
                    float alpha = wa + wb + wc + wd;
                    float red = wa*a.r + wb*b.r + wc*c.r + wd*d.r;
                    float green = wa*a.g + wb*b.g + wc*c.g + wd*d.g;
                    float blue = wa*a.b + wb*b.b + wc*c.b + wd*d.b;
                    if (bg.a == 255)
                    {
                        float remain = Math.Max(0f, 255f - alpha);
                        output[row+x] = new Color32(ToByte((red + remain*bg.r)/255f), ToByte((green + remain*bg.g)/255f), ToByte((blue + remain*bg.b)/255f), 255);
                    }
                    else if (alpha < 0.5f) output[row+x] = new Color32(0,0,0,0);
                    else output[row+x] = new Color32(ToByte(red/alpha), ToByte(green/alpha), ToByte(blue/alpha), ToByte(alpha));
                }
            }
            return output;
        }

        private static bool LooksLikePng(byte[] b)
        {
            return b != null && b.Length >= 8 && Read32(b, 0) == 0x89504e47 && Read32(b, 4) == 0x0d0a1a0a;
        }

        private bool ValidateNativePng(byte[] b, int region, out string reason)
        {
            reason = "Expected a static 8-bit RGB/RGBA PNG. Use a direct image URL, not an HTML share page or an unsupported format.";
            if (b == null || b.Length < 57) return false;
            if (b.Length > NativeLimit(region)) { reason = "Encoded PNG exceeds Rust's native byte limit of " + NativeLimit(region) + "."; return false; }
            if (!LooksLikePng(b)) return false;
            if (Read32(b, 8) != 13 || Read32(b, 12) != 0x49484452) return false;

            uint w = Read32(b, 16), h = Read32(b, 20);
            if (w == 0 || h == 0 || w > 2048 || h > 1024)
            {
                reason = "PNG dimensions exceed the configured limit.";
                return false;
            }

            if (b[24] != 8 || (b[25] != 2 && b[25] != 6) || b[26] != 0 || b[27] != 0 || b[28] != 0) return false;
            uint expectedWidth = region == 0 ? 512U : 2048U, expectedHeight = region == 0 ? 512U : 1024U;
            string warning = null;
            if (w != expectedWidth || h != expectedHeight)
            {
                warning = "Expected " + expectedWidth + "x" + expectedHeight + " for " + (region == 0 ? "head" : "body") + "; received " + w + "x" + h + ".";
                reason = warning; return false;
            }

            bool idat = false, endedIdat = false, palette = false;
            long imageBytes = 0;
            int offset = 8, chunks = 0;
            while (offset <= b.Length - 12)
            {
                if (++chunks > 8192) { reason = "Too many PNG chunks."; return false; }
                uint size = Read32(b, offset), type = Read32(b, offset + 4);
                if (size > (uint)(b.Length - offset - 12)) return false;
                for (int j = offset + 4; j < offset + 8; j++)
                    if (!((b[j] >= 65 && b[j] <= 90) || (b[j] >= 97 && b[j] <= 122))) return false;
                if ((b[offset + 6] & 32) != 0) return false;
                if (Crc(b, offset + 4, (int)size + 4) != Read32(b, offset + 8 + (int)size)) { reason = "PNG chunk CRC mismatch."; return false; }
                if (type == 0x6163544C || type == 0x6663544C || type == 0x66644154) { reason = "Animated PNG is not supported."; return false; }
                if (type == 0x49484452) { if (offset != 8 || size != 13) return false; }
                else if (type == 0x504c5445) { if (idat || palette || size == 0 || size > 768 || size % 3 != 0) return false; palette = true; }
                else if (type == 0x49444154) { if (endedIdat) return false; idat = true; imageBytes += size; }
                else if (type != 0x49454e44 && (b[offset + 4] & 32) == 0) return false;
                if (idat && type != 0x49444154) endedIdat = true;
                offset += (int)size + 12;
                if (type == 0x49454e44)
                {
                    if (size == 0 && idat && imageBytes > 0 && offset == b.Length)
                    {
                        if (!ImageProcessing.IsValidPNG(b, (int)expectedWidth, (int)expectedHeight))
                        {
                            reason = "Rust rejected this PNG.";
                            return false;
                        }
                        reason = warning;
                        return true;
                    }
                    return false;
                }
            }
            return false;
        }

        private static byte[] Existing(BasePlayer p, int region)
        {
            uint crc = region == 0 ? p.tattooHeadCrc : p.tattooBodyCrc;
            if (crc == 0) return Empty;
            byte[] data = FileStorage.server.Get(p.net.ID, region == 0 ? HeadPart : BodyPart, crc);
            if (data == null || data.Length == 0 || FileStorage.ComputeCrc(data) != crc)
                throw new InvalidOperationException("Existing tattoo texture missing or corrupt; no changes made.");
            return data;
        }

        private void Apply(BasePlayer p, byte[] head, byte[] body)
        {
            if (!Ready(p)) return;
            try
            {
                if (head == null) head = Existing(p, 0);
                if (body == null) body = Existing(p, 1);
                if ((head.Length != 0 && !ImageProcessing.IsValidPNG(head, 512, 512)) || (body.Length != 0 && !ImageProcessing.IsValidPNG(body, 2048, 1024)))
                {
                    ChatReply(p, "Native PNG validation failed; no changes made.");
                    return;
                }

                uint expectedHead = head.Length == 0 ? 0U : FileStorage.ComputeCrc(head);
                uint expectedBody = body.Length == 0 ? 0U : FileStorage.ComputeCrc(body);
                if ((head.Length > 0 && expectedHead == 0) || (body.Length > 0 && expectedBody == 0))
                {
                    ChatReply(p, "Invalid zero texture CRC; no changes made.");
                    return;
                }
                if (p.tattooHeadCrc == expectedHead && p.tattooBodyCrc == expectedBody)
                {
                    ChatReply(p, "Tattoo already matches. No changes needed.");
                    return;
                }

                p.ApplyTattoo(p, head, body);
                if (p.tattooHeadCrc != expectedHead || p.tattooBodyCrc != expectedBody)
                {
                    PrintWarning("Native tattoo CRC verification failed for " + p.UserIDString);
                    ChatReply(p, "Native result differs from requested textures. Inspect tattoos before retrying.");
                    return;
                }
                TrySaveRecovery(p,new LibraryPair{Head=head,Body=body});
                ChatReply(p, "Tattoo applied. Head CRC: " + p.tattooHeadCrc + "; body CRC: " + p.tattooBodyCrc + ".");
            }
            catch (Exception ex)
            {
                PrintWarning("Native tattoo import failed for " + p.UserIDString + ": " + ex.GetBaseException().Message);
                ChatReply(p, "Tattoo import failed: " + ex.GetBaseException().Message + " Check existing tattoos before retrying.");
            }
        }

        // Coordinates are top-left PNG pixels. No anatomical coordinates are guessed.
        public sealed class Region
        {
            public string Texture = "body";
            public string Side = "front";
            public int X, Y, Width, Height;
        }
        private const string EditorRoot = "TSA.Editor";
        private const string EditorCommand = "tsa.editor ";
        private readonly Dictionary<ulong, Editor> editors = new Dictionary<ulong, Editor>();
        private sealed class Editor
        {
            public BasePlayer Player, Target;
            public bool Remote;
            public ulong TargetId;
            public uint PreviewHead, PreviewBody;
            public bool PreviewSnapshot;
            public ulong Owner;
            public string Token = Guid.NewGuid().ToString("N");
            public string Side = "front", Name = "body", Url = "", Mode = "fit", Message = "Enter a direct image URL and press Enter, then Load.";
            public Region Area = new Region { Width = 2048, Height = 1024 };
            public int Page;
            public VisualMap Visual;
            public string Gender="male";
            public int VX=-1,VY=-1, VisualRevision;
            public int Scale = 100, Rotation = 0, Opacity = 100, X, Y;
            public bool FlipX,FlipY,ConfirmClose,ApplyQueued,StageIsClear,ConfirmDeleteDraft;
            public int Zoom=100,ZoomX=VW/2,ZoomY=VH/2,LayerSlot=-1,LayerRegion=-1;
            public bool CensorInverted;
            public uint LayerHead,LayerBody;
            public readonly List<PlacementLayer> Layers=new List<PlacementLayer>();
            public AppliedLayerBatch Applied;
            public bool Reediting;
            public string SourceName="";
            public float LastProgress;
            public int UiZoom=-1,UiZoomX=-1,UiZoomY=-1;
            public readonly Dictionary<string,string> UiControlKeys=new Dictionary<string,string>();
            public readonly Dictionary<string,string> SliderNames=new Dictionary<string,string>();
            public string UiStatus;
            public bool UiUrlDirty,PickerPending,PickerReady;
            public int PickerRevision;
            public bool Busy, Closed;
            public string PendingViewKey;
            public bool InitialMapWait, LoadingUiOpen;
            public float ViewLoadDeadline;
            public BasePreviewWork BasePreview;
            public bool BasePreviewWanted;
            public int FailedBaseRevision=-1;
            public float Last, LastRender = -100f;
            public Color32[] Source;
            public int SW, SH;
            public Color32[] StagePixels;
            public bool StageClear;
            public bool HasStage { get { return StagePixels != null; } }
            public readonly List<HistoryEntry> Undo = new List<HistoryEntry>(), Redo = new List<HistoryEntry>();
            public bool HasUndo { get { return Undo.Count != 0; } }
            public uint BaseHead, BaseBody, HistoryHead, HistoryBody, PreviewCrc;
            public Color32[] CachedHead, CachedBody, WorkPixels;
            public uint CachedHeadCrc, CachedBodyCrc;
            public bool UiOpen, PendingRender, PendingClear;
            public VisualMap UiMap;
            public int UiRegion = -1;
            public uint UiCrc = uint.MaxValue;
            public string UiOutline = null;
            public int DebounceRevision;
            public Oxide.Plugins.Timer PreviewTimer;
            public string DragName;
            public int DragRevision;
            public bool OwnPreview;
            public NetworkableId PreviewEntity;
            public Coroutine Render;
            public Job RenderJob;
        }
        // Session layers are immutable snapshots; they remain separate until a
        // confirmed Apply flattens a single native texture. Source arrays are
        // shared read-only. Existing Rust tattoos are always the base layer.
        private sealed class PlacementLayer
        {
            public VisualMap Map;
            public Region Area;
            public string Gender,View,Mode,Name;
            public Color32[] Source;
            public int SW,SH,VX,VY,Scale,Rotation,Opacity,X,Y;
            public bool FlipX,FlipY,UsesVisual;
        }
        // One confirmed personal Apply batch per open editor. No disk recovery path.
        // The immutable original native PNG is used instead of painting over the
        // flattened result. Both live texture CRCs must still match.
        private sealed class AppliedLayerBatch
        {
            public int Region;
            public uint Head,Body;
            public byte[] Base;
            public PlacementLayer[] Layers;
        }
        private bool AppliedMatches(Editor e,BasePlayer target)
        {
            return settings.EnableAppliedLayerEditing&&!e.Remote&&e.Applied!=null&&target!=null&&
                target.tattooHeadCrc==e.Applied.Head&&target.tattooBodyCrc==e.Applied.Body;
        }
        private void BeginAppliedEdit(BasePlayer p,Editor e)
        {
            if(e.Remote||!settings.EnableAppliedLayerEditing||e.Busy||e.RenderJob!=null||e.PendingRender||e.PreviewTimer!=null||HasUnsaved(e))
            {e.Message="Apply or discard the current design and wait for processing first.";DrawEditor(p,e);return;}
            var target=EditTarget(e);
            if(!AppliedMatches(e,target)||LibraryLocked(e.Owner))
            {e.Applied=null;e.Message="No editable applied batch on the unchanged, non-quarantined tattoo base.";DrawEditor(p,e);return;}
            var saved=e.Applied;
            ResetDesign(e);e.Reediting=true;e.LayerRegion=saved.Region;e.LayerHead=saved.Head;e.LayerBody=saved.Body;
            e.Layers.AddRange(saved.Layers);
            var first=saved.Layers[0];e.Visual=first.Map;e.Gender=first.Gender;e.Side=first.View;e.Area=CopyRegion(first.Area);e.Name=e.Area.Texture;e.Zoom=100;e.UiOpen=false;
            e.Message="Editing last applied batch. Select a layer, move it or remove it; Apply replaces this batch.";
            DrawEditor(p,e);ScheduleVisualPreview(p,e);
        }
        private void DuplicateActive(Editor e)
        {
            if(!ActivePlaced(e)||e.StageIsClear||e.Layers.Count+2>settings.MaxDraftLayers||!DesignMatchesBase(e)||!CanPickRegion(e,RegionIndex(e.Area)))
            {e.Message="Select a placed image and leave room for another layer first.";return;}
            if(e.LayerRegion<0){var target=EditTarget(e);e.LayerRegion=RegionIndex(e.Area);e.LayerHead=target.tattooHeadCrc;e.LayerBody=target.tattooBodyCrc;}
            int slot=e.LayerSlot<0?e.Layers.Count:Math.Min(e.LayerSlot,e.Layers.Count);
            e.Layers.Insert(slot,SnapshotLayer(e));e.LayerSlot=slot+1;
            Invalidate(e);e.Message="Layer duplicated. Move or transform the active copy.";
        }
        // Hit-test the same fit/crop/rotation/flip transform as ProjectTattoo.
        // Cross-view selections remain available through the explicit layer list.
        private int HitLayer(Editor e,int x,int y)
        {
            if(!settings.EnableDirectLayerSelection||e.Source!=null||e.Visual==null||e.StageIsClear)return -1;
            int picked=e.Visual.Pick[y*VW+x];if(picked<0)return -1;
            for(int i=e.Layers.Count-1;i>=0;i--)
            {
                var l=e.Layers[i];
                if(l.Map==null||l.Gender!=e.Gender||l.View!=e.Side||l.Opacity==0||l.Source==null||l.SW<1||l.SH<1||RegionIndex(l.Area)!=(picked<VHead?0:1))continue;
                double box=72*l.Scale/100.0,sx=box/l.SW,sy=box/l.SH;
                if(l.Mode!="stretch")sx=sy=l.Mode=="crop"?Math.Max(sx,sy):Math.Min(sx,sy);
                double a=l.Rotation*Math.PI/180,co=Math.Cos(a),si=Math.Sin(a),dx=x+.5-l.VX-l.X,dy=y+.5-l.VY-l.Y;
                double rx=co*dx+si*dy,ry=-si*dx+co*dy;
                if(Math.Abs(rx)>box*.5||Math.Abs(ry)>box*.5)continue;
                float sa=0,sr=0,sg=0,sb=0;
                SampleTransform(l.Source,l.SW,l.SH,rx,ry,co,si,sx,sy,l.Opacity/100f,l.FlipX,l.FlipY,box*.5,1,ref sa,ref sr,ref sg,ref sb);
                if(sa>=8)return i;
            }
            return -1;
        }
        private static Region CopyRegion(Region r)
        {return new Region{Texture=r.Texture,Side=r.Side,X=r.X,Y=r.Y,Width=r.Width,Height=r.Height};}
        private bool ActivePlaced(Editor e)
        {return e.Source!=null&&ValidRegion(e.Area)&&(e.Visual==null||e.VX>=0&&e.VY>=0);}
        private bool CanRenderDesign(Editor e)
        {return ActivePlaced(e)||e.Layers.Count>0||e.Reediting;}
        private bool HasUnsaved(Editor e)
        {return e.HasStage||e.Layers.Count>0||e.Source!=null||e.ApplyQueued||e.Reediting;}
        private PlacementLayer SnapshotLayer(Editor e)
        {
            return new PlacementLayer{Map=e.Visual,UsesVisual=e.Visual!=null,Area=CopyRegion(e.Area),Gender=e.Gender,View=e.Side,Mode=e.Mode,
                Name=string.IsNullOrEmpty(e.SourceName)?"Tattoo":e.SourceName,Source=e.Source,SW=e.SW,SH=e.SH,
                VX=e.VX,VY=e.VY,Scale=e.Scale,Rotation=e.Rotation,Opacity=e.Opacity,X=e.X,Y=e.Y,FlipX=e.FlipX,FlipY=e.FlipY};
        }
        private PlacementLayer[] DesignLayers(Editor e)
        {
            var list=new List<PlacementLayer>(e.Layers);
            if(ActivePlaced(e))list.Insert(e.LayerSlot<0?list.Count:Math.Min(e.LayerSlot,list.Count),SnapshotLayer(e));
            return list.ToArray();
        }
        private long SourceBytes(Editor e,Color32[] except=null)
        {
            var seen=new HashSet<Color32[]>();long bytes=0;
            foreach(var layer in e.Layers)
                if(layer.Source!=null&&seen.Add(layer.Source))bytes+=(long)layer.Source.Length*4;
            if(e.Source!=null&&e.Source!=except&&seen.Add(e.Source))bytes+=(long)e.Source.Length*4;
            if(e.Applied!=null)foreach(var layer in e.Applied.Layers)
                if(layer.Source!=null&&seen.Add(layer.Source))bytes+=(long)layer.Source.Length*4;
            return bytes;
        }
        private bool DesignMatchesBase(Editor e)
        {
            var target=EditTarget(e);
            return (!e.Reediting||AppliedMatches(e,target))&&(e.LayerRegion<0||(target!=null&&target.tattooHeadCrc==e.LayerHead&&target.tattooBodyCrc==e.LayerBody));
        }
        private bool CanPickRegion(Editor e,int n)
        {
            if(e.LayerRegion<0||e.LayerRegion==n)return true;
            e.Message="Apply or discard the current "+(e.LayerRegion==0?"head":"body")+" layers before editing the other texture.";
            return false;
        }
        private void ResetActive(Editor e,bool keepSource=false)
        {
            if(!keepSource){e.Source=null;e.SW=e.SH=0;e.SourceName="";e.Url="";e.UiUrlDirty=true;}
            e.VX=e.VY=-1;e.X=e.Y=e.Rotation=0;e.Scale=e.Opacity=100;e.FlipX=e.FlipY=false;e.LayerSlot=-1;
        }
        private void ResetDesign(Editor e,bool keepSource=false)
        {
            e.Reediting=false;e.Layers.Clear();e.LayerRegion=-1;e.LayerHead=e.LayerBody=0;ResetActive(e,keepSource);
            Invalidate(e);ReleasePreview(e);
        }
        private bool KeepActiveLayer(Editor e)
        {
            if(e.StageIsClear){e.Message="Apply or discard the staged clear before keeping a layer.";return false;}
            if(!ActivePlaced(e)){e.Message="Load an image and select a placement first.";return false;}
            if(e.Layers.Count>=settings.MaxDraftLayers){e.Message="Layer limit reached. Apply or remove a layer.";return false;}
            int n=RegionIndex(e.Area);
            if(!CanPickRegion(e,n)||!DesignMatchesBase(e)){e.Message="Design base changed. Discard the design and start again.";return false;}
            if(e.LayerRegion<0){var target=EditTarget(e);e.LayerRegion=n;e.LayerHead=target.tattooHeadCrc;e.LayerBody=target.tattooBodyCrc;}
            e.Layers.Insert(e.LayerSlot<0?e.Layers.Count:Math.Min(e.LayerSlot,e.Layers.Count),SnapshotLayer(e));
            ResetActive(e);Invalidate(e);e.Message="Layer kept. Load another image or select a layer to edit.";
            return true;
        }
        private bool SelectLayer(BasePlayer p,Editor e,int index)
        {
            if(index<0||index>=e.Layers.Count)return false;
            if(e.Source!=null){e.Message="Keep or discard the active image before editing another layer.";return false;}
            var layer=e.Layers[index];e.Layers.RemoveAt(index);
            Invalidate(e);ReleasePreview(e);
            e.Visual=layer.Map;e.Gender=layer.Gender;e.Side=layer.View;e.Mode=layer.Mode;e.Area=CopyRegion(layer.Area);e.Name=e.Area.Texture;
            e.Source=layer.Source;e.SW=layer.SW;e.SH=layer.SH;e.SourceName=layer.Name;e.Url="";
            e.VX=layer.VX;e.VY=layer.VY;e.Scale=layer.Scale;e.Rotation=layer.Rotation;e.Opacity=layer.Opacity;e.X=layer.X;e.Y=layer.Y;
            e.FlipX=layer.FlipX;e.FlipY=layer.FlipY;e.LayerSlot=index;e.Zoom=100;e.UiOpen=false;
            e.Message="Editing layer "+(index+1)+". Keep Layer to return it to the stack.";
            return true;
        }
        private int CropWidth(Editor e){return e.Visual==null?VW:Math.Max(1,VW*100/e.Zoom);}
        private int CropHeight(Editor e){return e.Visual==null?VH:Math.Max(1,VH*100/e.Zoom);}
        private int CropLeft(Editor e){return Math.Max(0,Math.Min(VW-CropWidth(e),e.ZoomX-CropWidth(e)/2));}
        private int CropTop(Editor e){return Math.Max(0,Math.Min(VH-CropHeight(e),e.ZoomY-CropHeight(e)/2));}
        private static Color32[] CropPreview(Color32[] pixels,int left,int top,int width,int height)
        {
            if(left==0&&top==0&&width==VW&&height==VH)return pixels;
            // Pure display crop, retaining exact picking alignment. Never alter output UV pixels.
            var cropped=new Color32[width*height];
            for(int y=0;y<height;y++)
                Array.Copy(pixels,(VH-top-height+y)*VW+left,cropped,y*width,width);
            return cropped;
        }
        private void SetZoom(Editor e,int zoom)
        {
            if(e.Visual==null)return;
            if(e.StageIsClear){e.Message="Apply or discard the staged clear before changing zoom.";return;}
            if(e.Zoom==100&&zoom>100&&e.VX>=0){e.ZoomX=e.VX+e.X;e.ZoomY=e.VY+e.Y;}
            e.Zoom=zoom;if(zoom==100){e.ZoomX=VW/2;e.ZoomY=VH/2;}
            Invalidate(e);ReleasePreview(e);e.UiOpen=false;
            e.Message=zoom==100?"Full body view.":"Zoomed view. Drag PAN to move vertically.";
        }
        private void SetCameraPan(Editor e,int pan)
        {
            if(e.Visual==null||e.StageIsClear)return;
            int height=CropHeight(e);int top=SliderNumber(pan/100f,0,VH-height);
            e.ZoomY=top+height/2;Invalidate(e);ReleasePreview(e);e.UiOpen=false;
        }
        private static float PanFraction(int top,int height)
        {return height>=VH?.5f:1f-top/(float)(VH-height);}
        private sealed class DraftData
        {
            public uint Head,Body;
            public int Region;
            public PlacementLayer[] Layers;
        }
        private readonly object draftDiskLock=new object();
        private string DraftPath(ulong owner)
        {return Path.Combine(Oxide.Core.Interface.Oxide.DataDirectory,"TattooSignArtist","drafts",owner.ToString(CultureInfo.InvariantCulture)+".draft");}
        private static void WriteDraftLayer(BinaryWriter writer,PlacementLayer layer,Job cancel)
        {
            writer.Write(layer.UsesVisual);writer.Write(layer.Gender);writer.Write(layer.View);writer.Write(layer.Mode);writer.Write(layer.Name??"Tattoo");
            writer.Write(layer.Area.Texture);writer.Write(layer.Area.Side??"front");writer.Write(layer.Area.X);writer.Write(layer.Area.Y);writer.Write(layer.Area.Width);writer.Write(layer.Area.Height);
            writer.Write(layer.SW);writer.Write(layer.SH);writer.Write(layer.VX);writer.Write(layer.VY);writer.Write(layer.Scale);writer.Write(layer.Rotation);writer.Write(layer.Opacity);writer.Write(layer.X);writer.Write(layer.Y);writer.Write(layer.FlipX);writer.Write(layer.FlipY);
            var buffer=new byte[65536];
            for(int offset=0;offset<layer.Source.Length;)
            {
                if(cancel.Cancelled)throw new OperationCanceledException();
                int count=Math.Min(buffer.Length/4,layer.Source.Length-offset);
                for(int i=0;i<count;i++){var pixel=layer.Source[offset+i];int at=i*4;buffer[at]=pixel.r;buffer[at+1]=pixel.g;buffer[at+2]=pixel.b;buffer[at+3]=pixel.a;}
                writer.Write(buffer,0,count*4);offset+=count;
            }
        }
        private void SaveDraftFile(string path,DraftData draft,long budget,Job cancel)
        {
            long bytes=0;foreach(var layer in draft.Layers)bytes+=(long)layer.Source.Length*4;
            if(bytes>budget)throw new InvalidDataException("Draft exceeds the source memory budget.");
            lock(draftDiskLock)
            {
                if(cancel.Cancelled)throw new OperationCanceledException();
                string folder=Path.GetDirectoryName(path);Directory.CreateDirectory(folder);
                long total=0;
                foreach(string file in Directory.GetFiles(folder,"*.draft"))if(file!=path)total+=new FileInfo(file).Length;
                if(total+bytes+65536>512L*1048576)throw new IOException("Server draft storage quota reached.");
                AtomicWrite(path,stream=>{
                    using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
                    {
                        writer.Write(0x54534138);writer.Write(1);writer.Write(draft.Head);writer.Write(draft.Body);writer.Write(draft.Region);writer.Write(draft.Layers.Length);
                        foreach(var layer in draft.Layers)WriteDraftLayer(writer,layer,cancel);
                        if(cancel.Cancelled)throw new OperationCanceledException();
                    }
                });
            }
        }
        private DraftData ReadDraftFile(string path,long budget,int maxLayers,Job cancel)
        {
            lock(draftDiskLock)
            using(var stream=File.OpenRead(path))
            using(var reader=new BinaryReader(stream))
            {
                if(stream.Length>budget+65536||reader.ReadInt32()!=0x54534138||reader.ReadInt32()!=1)throw new InvalidDataException("Unsupported or oversized draft.");
                var draft=new DraftData{Head=reader.ReadUInt32(),Body=reader.ReadUInt32(),Region=reader.ReadInt32()};
                int count=reader.ReadInt32();
                if(count<1||count>maxLayers||(draft.Region!=0&&draft.Region!=1))throw new InvalidDataException("Invalid draft layer count or region.");
                draft.Layers=new PlacementLayer[count];long remaining=budget;
                for(int k=0;k<count;k++)
                {
                    if(cancel.Cancelled)throw new OperationCanceledException();
                    var layer=new PlacementLayer{UsesVisual=reader.ReadBoolean(),Gender=reader.ReadString(),View=reader.ReadString(),Mode=reader.ReadString(),Name=reader.ReadString()};
                    layer.Area=new Region{Texture=reader.ReadString(),Side=reader.ReadString(),X=reader.ReadInt32(),Y=reader.ReadInt32(),Width=reader.ReadInt32(),Height=reader.ReadInt32()};
                    layer.SW=reader.ReadInt32();layer.SH=reader.ReadInt32();layer.VX=reader.ReadInt32();layer.VY=reader.ReadInt32();
                    layer.Scale=reader.ReadInt32();layer.Rotation=reader.ReadInt32();layer.Opacity=reader.ReadInt32();layer.X=reader.ReadInt32();layer.Y=reader.ReadInt32();layer.FlipX=reader.ReadBoolean();layer.FlipY=reader.ReadBoolean();
                    string parsed;
                    if(!ValidRegion(layer.Area)||RegionIndex(layer.Area)!=draft.Region||!TryMode(layer.Mode,out parsed)||
                        (layer.Gender!="male"&&layer.Gender!="female")||!IsModelView(layer.View)||
                        layer.Name.Length>80||layer.SW<1||layer.SH<1||layer.SW>8192||layer.SH>8192||(long)layer.SW*layer.SH>4194304||
                        layer.Scale<1||layer.Scale>500||layer.Rotation<0||layer.Rotation>=360||layer.Opacity<0||layer.Opacity>100)
                        throw new InvalidDataException("Invalid draft layer.");
                    if(layer.UsesVisual&&(layer.VX<0||layer.VX>=VW||layer.VY<0||layer.VY>=VH||
                        (long)layer.VX+layer.X<0||(long)layer.VX+layer.X>=VW||(long)layer.VY+layer.Y<0||(long)layer.VY+layer.Y>=VH))
                        throw new InvalidDataException("Invalid visual placement.");
                    if(!layer.UsesVisual&&(Math.Abs((long)layer.X)>layer.Area.Width||Math.Abs((long)layer.Y)>layer.Area.Height))
                        throw new InvalidDataException("Invalid UV offset.");
                    long length=(long)layer.SW*layer.SH*4;
                    if(length>remaining||length>stream.Length-stream.Position)throw new InvalidDataException("Draft source budget exceeded.");
                    remaining-=length;layer.Source=new Color32[layer.SW*layer.SH];
                    for(int offset=0;offset<layer.Source.Length;)
                    {
                        if(cancel.Cancelled)throw new OperationCanceledException();
                        int amount=Math.Min(16384,layer.Source.Length-offset);byte[] raw=reader.ReadBytes(amount*4);
                        if(raw.Length!=amount*4)throw new EndOfStreamException();
                        for(int i=0;i<amount;i++){int at=i*4;layer.Source[offset+i]=new Color32(raw[at],raw[at+1],raw[at+2],raw[at+3]);}
                        offset+=amount;
                    }
                    draft.Layers[k]=layer;
                }
                if(stream.Position!=stream.Length)throw new InvalidDataException("Unexpected draft bytes.");
                return draft;
            }
        }
        private void StartDraftOperation(BasePlayer p,Editor e,string operation)
        {
            if(e.Remote||operation!="save"&&operation!="load"&&operation!="delete")return;
            if(operation=="delete"&&!e.ConfirmDeleteDraft){e.ConfirmDeleteDraft=true;e.Message="Press Confirm to delete the saved draft. Current design is unaffected.";DrawEditor(p,e);return;}
            e.ConfirmDeleteDraft=false;
            if(e.Busy||e.RenderJob!=null||e.PendingRender||e.PreviewTimer!=null||Volatile.Read(ref workerCount)>=workerLimit)
            {e.Message="Wait for current processing before accessing drafts.";DrawEditor(p,e);return;}
            if(operation=="load"&&(HasUnsaved(e)||e.Source!=null))
            {e.Message="Discard or apply the current design before loading a draft.";DrawEditor(p,e);return;}
            DraftData draft=null;
            if(operation=="save")
            {
                if(e.Reediting){e.Message="Apply or discard the applied-batch edit before saving a draft.";DrawEditor(p,e);return;}
                if(!CanRenderDesign(e)||e.StageIsClear||!DesignMatchesBase(e))
                {e.Message="Place an image on an unchanged base before saving a draft.";DrawEditor(p,e);return;}
                var layers=DesignLayers(e);
                if(layers.Length>settings.MaxDraftLayers){e.Message="Too many layers for a draft.";DrawEditor(p,e);return;}
                var target=EditTarget(e);draft=new DraftData{Head=target.tattooHeadCrc,Body=target.tattooBodyCrc,Region=RegionIndex(e.Area),Layers=layers};
            }
            if(operation=="load")e.Applied=null; // Avoid retaining a second full source stack during draft load.
            e.Busy=true;e.RenderJob=new Job();e.Message=operation=="save"?"Saving draft...":operation=="delete"?"Deleting draft...":"Loading draft...";DrawEditor(p,e);
            try{e.Render=ServerMgr.Instance.StartCoroutine(DraftRoutine(p,e,operation,draft,e.RenderJob));}
            catch(Exception ex){e.Busy=false;e.RenderJob=null;e.Message="Draft operation failed: "+ex.Message;DrawEditor(p,e);}
        }
        private IEnumerator DraftRoutine(BasePlayer p,Editor e,string operation,DraftData draft,Job cancel)
        {
            try
            {
                string path=DraftPath(e.Owner);long budget=settings.MaxEditorSourceMiB*1048576L;int maxLayers=settings.MaxDraftLayers;
                Interlocked.Increment(ref workerCount);
                var work=Task.Run(()=>{
                    try
                    {
                        if(operation=="save"){SaveDraftFile(path,draft,budget,cancel);return draft;}
                        if(operation=="delete"){lock(draftDiskLock){if(cancel.Cancelled)throw new OperationCanceledException();if(File.Exists(path))File.Delete(path);}return (DraftData)null;}
                        if(!File.Exists(path))throw new InvalidDataException("No saved draft found.");
                        return ReadDraftFile(path,budget,maxLayers,cancel);
                    }
                    finally{Interlocked.Decrement(ref workerCount);}
                });
                work.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                while(!work.IsCompleted){if(e.Closed||!EditorAllowed(p,e))cancel.Cancelled=true;yield return null;}
                if(cancel.Cancelled||e.Closed||!EditorAllowed(p,e))yield break;
                DraftData loaded=null;string error=null;
                try{loaded=work.GetAwaiter().GetResult();}catch(Exception ex){error=ex.GetBaseException().Message;}
                if(error!=null){e.Message="Draft operation failed: "+error;yield break;}
                if(operation=="save")e.Message="Draft saved locally. It can be reopened after disconnect or restart.";
                else if(operation=="delete")e.Message="Saved draft deleted. Current design unchanged.";
                else
                {
                    var target=EditTarget(e);
                    if(target.tattooHeadCrc!=loaded.Head||target.tattooBodyCrc!=loaded.Body){e.Message="Saved tattoos changed since the draft. It was not loaded.";yield break;}
                    foreach(var layer in loaded.Layers)
                    {
                        if(!layer.UsesVisual)continue;
                        string key=layer.Gender+"-"+layer.View;VisualMap map;
                        float deadline=Time.realtimeSinceStartup+30f;
                        while(!TryAcquireVisualMap(key,out map,out error))
                        {
                            if(error!=null){e.Message="Draft model unavailable: "+error;yield break;}
                            if(stopping||cancel.Cancelled||!EditorAllowed(p,e))yield break;
                            if(Time.realtimeSinceStartup>deadline){e.Message="Draft model load timed out. Retry after cache warmup.";yield break;}
                            yield return null;
                        }
                        layer.Map=map;
                        int pick=map.Pick[layer.VY*VW+layer.VX];
                        if(pick<0||(pick<VHead)!=(loaded.Region==0)){e.Message="Draft model mapping changed. Draft not loaded.";yield break;}
                    }
                    // CRC and permissions can change while a cold map is loading.
                    if(stopping||cancel.Cancelled||!EditorAllowed(p,e))yield break;
                    target=EditTarget(e);
                    if(target.tattooHeadCrc!=loaded.Head||target.tattooBodyCrc!=loaded.Body){e.Message="Saved tattoos changed during draft load. Draft not loaded.";yield break;}
                    ResetDesign(e);e.Layers.AddRange(loaded.Layers);e.LayerRegion=loaded.Region;e.LayerHead=loaded.Head;e.LayerBody=loaded.Body;
                    var first=loaded.Layers[0];e.Visual=first.Map;e.Gender=first.Gender;e.Side=first.View;e.Name=first.Area.Texture;e.Area=CopyRegion(first.Area);e.Zoom=100;e.UiOpen=false;
                    e.Message="Draft loaded. Select a layer to edit or Apply after preview.";
                }
            }
            finally
            {
                e.Busy=false;e.Render=null;e.RenderJob=null;
                if(!e.Closed&&EditorAllowed(p,e)){DrawEditor(p,e);if(operation=="load")ScheduleVisualPreview(p,e);}
            }
        }
        private int WidthFor(int region) { return region == 0 ? 512 : 2048; }
        private int HeightFor(int region) { return region == 0 ? 512 : 1024; }
        private static int RegionIndex(Region r) { return r.Texture == "head" ? 0 : 1; }
        private bool ValidRegion(Region r)
        {
            if (r == null || (r.Texture != "body" && r.Texture != "head") || (r.Side != "front" && r.Side != "back")) return false;
            int n = RegionIndex(r);
            return r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 && (long)r.X+r.Width <= WidthFor(n) && (long)r.Y+r.Height <= HeightFor(n);
        }
        private static bool SafeName(string n)
        {
            if (string.IsNullOrEmpty(n) || n.Length > 24) return false;
            foreach (char c in n) if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-') return false;
            return n != "head" && n != "body";
        }
        private void ConfigureRegion(BasePlayer p, string[] a)
        {
            if (!Allowed(p)) return;
            if (settings.Regions == null) settings.Regions = new Dictionary<string, Region>();
            if (a.Length == 2 && a[1] == "list")
            {
                string msg = "Calibrated UV regions (top-left pixels):";
                foreach (var pair in settings.Regions) if (ValidRegion(pair.Value)) { var r = pair.Value; msg += "\n" + pair.Key + " " + r.Texture + " " + r.Side + " " + r.X + " " + r.Y + " " + r.Width + " " + r.Height; }
                ChatReply(p, msg); return;
            }
            if (!CanModerate(p)) { ChatReply(p, "Changing shared UV regions requires "+AdminPerm+"."); return; }
            if (a.Length == 3 && a[1] == "remove" && SafeName(a[2])) { settings.Regions.Remove(a[2]); Config.WriteObject(settings,true); ChatReply(p,"Region removed."); return; }
            int x,y,w,h;
            if (a.Length != 9 || a[1] != "set" || !SafeName(a[2]) || !int.TryParse(a[5],out x) || !int.TryParse(a[6],out y) || !int.TryParse(a[7],out w) || !int.TryParse(a[8],out h))
            { ChatReply(p,"/tsil region set <name> <head|body> <front|back> <x> <y> <width> <height>\n/tsil region list | /tsil region remove <name>"); return; }
            var area = new Region { Texture=a[3], Side=a[4], X=x,Y=y,Width=w,Height=h };
            if (!ValidRegion(area)) { ChatReply(p,"Region outside native texture bounds."); return; }
            if (settings.Regions.Count >= 40 && !settings.Regions.ContainsKey(a[2])) { ChatReply(p,"Maximum 40 regions."); return; }
            settings.Regions[a[2]] = area; Config.WriteObject(settings,true); ChatReply(p,"Calibrated region saved: " + a[2] + ". Reopen editor to select it.");
        }
        // The owner is the CUI recipient; the target owns the tattoo textures.
        // Never infer the target from a client-supplied UI command.
        private bool RemoteLocked(ulong id,Editor except=null)
        {
            foreach(var e in editors.Values)
                if(e!=except&&!e.Closed&&e.Remote&&e.TargetId==id)return true;
            return false;
        }
        private BasePlayer EditTarget(Editor e){return e.Remote?e.Target:e.Player;}
        private bool EditorAllowed(BasePlayer owner,Editor e)
        {
            if(owner==null||e==null||e.Closed||e.Player!=owner||e.Owner!=owner.userID)return false;
            Editor current;
            if(!editors.TryGetValue(e.Owner,out current)||current!=e)return false;
            if(!e.Remote)return Allowed(owner);
            return CanModerate(owner)&&TargetReady(e.Target)&&e.Target.userID==e.TargetId&&!RemoteLocked(e.TargetId,e);
        }
        private bool EditorReady(BasePlayer owner,Editor e)
        {
            if(!EditorAllowed(owner,e)||e.PendingViewKey!=null)return false;
            if(!e.Remote)return Ready(owner);
            if(jobs.ContainsKey(e.TargetId)){e.Message="Target import is active.";return false;}
            return true;
        }
        private void CloseTargetEditors(BasePlayer target,Editor keep=null)
        {
            if(target==null)return;
            foreach(var e in new List<Editor>(editors.Values))
            {
                if(e==keep||e.Closed)continue;
                if(e.Owner==target.userID||(e.Remote&&e.TargetId==target.userID))CloseEditorSession(e);
            }
        }
        private void OpenRemoteEditor(BasePlayer actor,BasePlayer target)
        {
            if(!CanModerate(actor)||actor==null)return;
            if(NativeBusy(actor.userID)){AdminReply(actor,"Finish or discard your native session first.");return;}
            if(!TargetReady(target)){AdminReply(actor,"Target must be alive, spawned and outside the native tattoo editor.");return;}
            if(RemoteLocked(target.userID)){AdminReply(actor,"Target already has a moderator editing session. Close it or use admin cancel.");return;}
            if(jobs.ContainsKey(actor.userID)||jobs.ContainsKey(target.userID)){AdminReply(actor,"An import is active. Cancel it or retry after completion.");return;}
            int count=editors.Count;
            if(editors.ContainsKey(actor.userID))count--;
            if(target.userID!=actor.userID&&editors.ContainsKey(target.userID))count--;
            if(count>=settings.MaxOpenEditors){admissionRejected++;AdminReply(actor,"Editor limit reached.");return;}
            if(!ReserveSessions(count+1,activeLibraryPreviews.Count)){AdminReply(actor,"Server session reservation limit reached.");return;}
            CloseEditor(actor);CloseTargetEditors(target);CloseModeration(actor);CloseLibrary(actor);
            var e=new Editor{Player=actor,Owner=actor.userID,Target=target,TargetId=target.userID,Remote=true,
                Last=Time.realtimeSinceStartup,Mode=settings.ResizeMode};
            editors[actor.userID]=e;RecordCapacity();WakePump(editorPrunePump);
            QueueVisualChange(actor,e,DefaultMannequinGender(target),DefaultModelView(),true);
        }
        private string DefaultMannequinGender(BasePlayer target)
        {
            if(settings.AutoSelectMannequinGender&&target!=null)
                try{return target.IsFemale?"female":"male";}catch(Exception){ }
            return "male";
        }
        private string LibraryMannequinGender(LibraryUi ui)
        {
            if(!settings.AutoSelectMannequinGender)return "male";
            if(ui.Actor!=null&&ui.Actor.userID==ui.Target)return DefaultMannequinGender(ui.Actor);
            foreach(var p in BasePlayer.activePlayerList)if(p!=null&&p.userID==ui.Target)return DefaultMannequinGender(p);
            foreach(var p in BasePlayer.sleepingPlayerList)if(p!=null&&p.userID==ui.Target)return DefaultMannequinGender(p);
            return "male"; // Offline target with no live/sleeping entity; manual selection remains available.
        }
        private void OpenEditor(BasePlayer p)
        {
            Editor e;
            if(editors.TryGetValue(p.userID,out e)&&e.Remote)CloseEditor(p);
            if (!Ready(p)) return;
            CloseModeration(p);CloseLibrary(p);
            if (editors.TryGetValue(p.userID,out e)) { e.Last=Time.realtimeSinceStartup; e.UiOpen=false; DrawEditor(p,e); return; }
            if (editors.Count >= settings.MaxOpenEditors || jobs.ContainsKey(p.userID)) { admissionRejected++;ChatReply(p,"Editor limit reached or import already active."); return; }
            if(!ReserveSessions(editors.Count+1,activeLibraryPreviews.Count)){ChatReply(p,"Server session reservation limit reached.");return;}
            e = new Editor { Player=p, Owner=p.userID, Last=Time.realtimeSinceStartup, Mode=settings.ResizeMode };
            editors[p.userID]=e;RecordCapacity();WakePump(editorPrunePump); QueueVisualChange(p,e,DefaultMannequinGender(p),DefaultModelView(),true);
        }
        private void ReleasePreview(Editor e)
        {
            if (e.OwnPreview && e.PreviewCrc != 0 && FileStorage.server != null)
            {
                // A CRC slot may be shared with another open editor. Transfer ownership if necessary.
                Editor other = null;
                foreach (var a in editors.Values) if (a != e && a.PreviewCrc == e.PreviewCrc && a.PreviewEntity.Equals(e.PreviewEntity)) { other=a; break; }
                if (other != null) other.OwnPreview=true;
                else try { if (FileStorage.server.GetCrc(e.PreviewEntity,(ulong)e.PreviewCrc)==e.PreviewCrc) FileStorage.server.Remove(e.PreviewEntity,(ulong)e.PreviewCrc); } catch (Exception ex) { PrintWarning("Preview cleanup: " + ex.Message); }
            }
            CancelBasePreview(e);
            e.PreviewCrc=0; e.OwnPreview=false; e.PreviewSnapshot=false;
        }
        private void Invalidate(Editor e)
        {
            CancelBasePreview(e);
            e.VisualRevision++; e.DebounceRevision++; e.StagePixels=null; e.StageClear=false;e.StageIsClear=false; e.PendingRender=false;e.ApplyQueued=false;e.ConfirmClose=false;
            if(e.PreviewTimer!=null){e.PreviewTimer.Destroy();e.PreviewTimer=null;}
            if(e.RenderJob!=null&&!e.Busy)e.RenderJob.Cancelled=true;
        }
        private void CloseEditor(BasePlayer p)
        {
            Editor e;
            if (!editors.TryGetValue(p.userID,out e)) return;
            CloseEditorSession(e);
        }
        private void CloseEditorSession(Editor e)
        {
            if(e.Closed)return;
            e.Closed=true; e.PendingViewKey=null; CancelBasePreview(e); CancelPickerUi(e);
            if(e.PreviewTimer!=null){e.PreviewTimer.Destroy();e.PreviewTimer=null;}
            if(e.RenderJob!=null)e.RenderJob.Cancelled=true;
            if(e.RenderJob!=null&&e.Render!=null&&ServerMgr.Instance!=null)ServerMgr.Instance.StopCoroutine(e.Render);
            Job j;if(jobs.TryGetValue(e.Owner,out j)&&j.Editor==e)Cancel(j);
            if(e.Player!=null&&e.Player.IsConnected)CuiHelper.DestroyUi(e.Player,EditorRoot);
            ReleasePreview(e);editors.Remove(e.Owner);
        }
        private void PruneEditors()
        {
            foreach (var mod in Snapshot(modPruneScratch,moderationUi.Values)) if (mod.Player == null || !CanModerate(mod.Player) || !mod.Player.IsConnected || Time.realtimeSinceStartup-mod.Last>600f) { if(mod.Player!=null)CloseModeration(mod.Player); else moderationUi.Remove(mod.Owner); }
            foreach (var e in Snapshot(editorPruneScratch,editors.Values))
                if (!EditorAllowed(e.Player,e) || Time.realtimeSinceStartup-e.Last>settings.EditorIdleMinutes*60f) CloseEditorSession(e);
        }
        private static string F(float n) { return n.ToString("0.####",CultureInfo.InvariantCulture); }
        private static string A(float x,float y) { return F(x)+" "+F(y); }
        private static string Cmd(Editor e,string cmd) { return EditorCommand+e.Token+" "+cmd; }
        private void Label(CuiElementContainer c,string t,float x,float y,float w,float h,int size=14,TextAnchor align=TextAnchor.MiddleLeft,string color=UiText)
        { c.Add(new CuiLabel { Text={Text=ThemeLabelText(t),FontSize=size,Align=align,Color=ThemeSection(t)?UiAccent:size<=12&&color==UiText?UiMuted:color},RectTransform={AnchorMin=A(x,y),AnchorMax=A(x+w,y+h)} },"TSA.Controls.Content"); }
        private void Btn(CuiElementContainer c,Editor e,string text,string cmd,float x,float y,float w,float h,bool active=false)
        { ThemeButton(c,"TSA.Controls.Content",text,Cmd(e,cmd),EditorButtonColor(e,cmd,active),x,y,w,h,cmd.StartsWith("layeredit ",StringComparison.Ordinal)); }
                // Mesh-derived, orthographic projection maps generated from the supplied client meshes.
        private const int VW=320,VH=512,VHead=512*512,VBody=2048*1024;
        private const int PickStep=10;
        private sealed class HitCell { public int X,Y,X1,Y1,Pick; public string Min,Max; }
        private sealed class VisualMap
        {
            public int[] Pick, Offsets, Atlas;
            public int[] SampleXY; // Optional per-atlas-texel subpixel screen coordinate (TSA6).
            public Color32[] Base;
            public byte[] BasePng;
            public byte[] TattooShade; // Original grayscale lighting, shared with this view.
            public string TextureWarning;
            public List<HitCell> Hits;
            // Full-view JSON batches are cached on the main thread, using only
            // a placeholder for the per-session token and picker revision.
            public readonly Dictionary<int,string> PickerTemplates=new Dictionary<int,string>();
            public long PickerTemplateBytes;
            public long LastUse;
            public long Bytes { get { return 4L*(Pick.Length+Offsets.Length+Atlas.Length+Base.Length)+Hits.Count*160L+(BasePng==null?0:BasePng.Length)+(TattooShade==null?0:TattooShade.Length)+PickerTemplateBytes+(SampleXY==null?0:4L*SampleXY.Length); } }
        }
        private sealed class HistoryEntry { public int Region; public byte[] Data; }
        private readonly Dictionary<string,VisualMap> modelCache=new Dictionary<string,VisualMap>();
        private long useClock,cacheHits,cacheMisses,uiBytes,uiMessages,renderCount,candidateCount,renderTicks,mainDecodeTicks,encodeTicks;
        private int workerCount,workerLimit,debounceMs,historyLimit,cacheMiB;
        private Color32[] blankHead,blankBody;
        private long historyBudget;
        private void ConfigurePerformance()
        {
            string profile=(settings.PerformanceProfile??"balanced").ToLowerInvariant();
            if(profile!="performance"&&profile!="quality")profile="balanced";
            settings.PerformanceProfile=profile;
            bool fast=profile=="performance",quality=profile=="quality";
            debounceMs=settings.PreviewDebounceMs<=0?(fast?500:quality?150:250):Math.Max(100,Math.Min(2000,settings.PreviewDebounceMs));
            workerLimit=settings.MaxRenderWorkers<=0?(fast?1:2):Math.Max(1,Math.Min(4,settings.MaxRenderWorkers));
            cacheMiB=settings.ModelCacheMiB<=0?(fast?32:quality?128:64):Math.Max(8,Math.Min(256,settings.ModelCacheMiB));
            historyLimit=settings.UndoHistory<=0?(fast?3:quality?10:5):Math.Max(1,Math.Min(20,settings.UndoHistory));
            historyBudget=(fast?16L:quality?64L:32L)*1048576;
        }
        private long CacheBytes(){long n=0;foreach(var m in modelCache.Values)n+=m.Bytes;return n;}
        private void TrimCache()
        {
            while(CacheBytes()>cacheMiB*1048576L&&modelCache.Count>0)
            {
                string key=null;long oldest=long.MaxValue;
                foreach(var pair in modelCache)if(pair.Value.LastUse<oldest){key=pair.Key;oldest=pair.Value.LastUse;}
                modelCache.Remove(key); // Editors and active workers retain their immutable map reference.
            }
        }
        // One bounded map worker. Its only inputs are the captured folder/key;
        // it never touches Unity objects, players, cache dictionaries or CUI.
        private string visualMapFolder, loadingMapKey;
        private Task<VisualMap> loadingMap;
        private int mapEpoch, loadingMapEpoch;
        private readonly List<string> mapQueue=new List<string>();
        private readonly Dictionary<string,string> mapFailures=new Dictionary<string,string>();
        private long mapWorkerTicks,mapMainTicks,mapLoadCount,mapLoadFailures,mapMainMax;
        private long uiMainTicks,uiMainMax,openMainTicks,openMainMax,openCount,baseWorkerTicks,basePreviewCount,baseCaptureTicks,baseCaptureMax;
        private long uiJsonTicks,uiJsonMax,uiPublishTicks,uiPublishMax,uiControlSkipped,uiControlUpdated,uiStatusSkipped;
        private long pickerHits,pickerMisses,pickerBatches,pickerButtons,pickerGeometryTicks,pickerGeometryMax,pickerBatchMax;
        private static string[] AllMapKeys()
        {return new[]{"male-"+OrbitKey(0),"female-"+OrbitKey(0)};}
        private VisualMap FindVisualMap(string key)
        {
            VisualMap map;
            if(modelCache.TryGetValue(key,out map))return map;
            // A layer or an open editor can retain an immutable map after LRU eviction.
            foreach(var e in editors.Values)
            {
                if(e.Visual!=null&&e.Gender+"-"+e.Side==key)return e.Visual;
                foreach(var layer in e.Layers)if(layer.Map!=null&&layer.Gender+"-"+layer.View==key)return layer.Map;
                if(e.Applied!=null)foreach(var layer in e.Applied.Layers)if(layer.Map!=null&&layer.Gender+"-"+layer.View==key)return layer.Map;
            }
            return null;
        }
        private string DefaultModelView()
        {return OrbitKey(0);}
        private static bool IsOrbitView(string view)
        {
            if(view==null||!view.StartsWith("orbit",StringComparison.Ordinal))return false;
            bool bare=view.EndsWith("n",StringComparison.Ordinal);int len=view.Length-(bare?1:0);
            if(len!=8&&len!=12)return false;
            int angle,encoded=90;
            if(!int.TryParse(view.Substring(5,3),NumberStyles.None,CultureInfo.InvariantCulture,out angle)||angle<0||angle>=360||angle%30!=0)return false;
            if(len==12&&(view[8]!='p'||!int.TryParse(view.Substring(9,3),NumberStyles.None,CultureInfo.InvariantCulture,out encoded)))return false;
            int pitch=encoded-90;
            return (pitch==0||pitch==45||pitch==-45||pitch==90||pitch==-90)&&view==OrbitKey(angle,pitch,bare);
        }
        private static bool IsModelView(string view)
        {return view=="front"||view=="back"||view=="side-a"||view=="side-b"||IsOrbitView(view);}
        private static string OrbitKey(int angle,int pitch=0,bool bare=true)
        {
            angle=(angle%360+360)%360;if(Math.Abs(pitch)==90)angle=0;
            return "orbit"+angle.ToString("000",CultureInfo.InvariantCulture)+(pitch==0?"":"p"+(pitch+90).ToString("000",CultureInfo.InvariantCulture))+(bare?"n":"");
        }
        private static int ViewAngle(string view)
        {return IsOrbitView(view)?int.Parse(view.Substring(5,3),CultureInfo.InvariantCulture):view=="back"?180:view=="side-a"?90:view=="side-b"?270:0;}
        private static int ViewPitch(string view)
        {return IsOrbitView(view)&&view.Length>=12?int.Parse(view.Substring(9,3),CultureInfo.InvariantCulture)-90:0;}
        private static bool IsBareOrbit(string view)
        {return IsOrbitView(view)&&view.EndsWith("n",StringComparison.Ordinal);}
        private bool ShowCensor(bool inverted)
        {return settings.EnablePreviewCensorship&&(settings.DefaultPreviewCensorship!=inverted);}
        private static string LegacyView(string view)
        {int angle=ViewAngle(view);return angle<45||angle>=315?"front":angle<135?"side-a":angle<225?"back":"side-b";}
        private void RequestVisualMap(string key,bool priority)
        {
            if(stopping||FindVisualMap(key)!=null||mapFailures.ContainsKey(key))return;
            if(loadingMap!=null&&loadingMapEpoch==mapEpoch&&loadingMapKey==key)return;
            int index=mapQueue.IndexOf(key);
            if(index>=0){if(!priority||index==0)return;mapQueue.RemoveAt(index);}
            if(priority)mapQueue.Insert(0,key);else mapQueue.Add(key);WakePump(mapPump);
        }
        private void QueueAllVisualMaps()
        {
            foreach(string key in AllMapKeys())RequestVisualMap(key,false);
            // Remaining views are loaded only when requested.
        }
        private bool TryAcquireVisualMap(string key,out VisualMap map,out string error)
        {
            map=FindVisualMap(key);error=null;
            if(map!=null){cacheHits++;map.LastUse=++useClock;modelCache[key]=map;TrimCache();return true;}
            if(mapFailures.TryGetValue(key,out error))return false;
            RequestVisualMap(key,true);return false;
        }
        private void QueueVisualChange(BasePlayer p,Editor e,string gender,string view,bool initial)
        {
            e.PendingViewKey=gender+"-"+view;e.InitialMapWait=initial;e.ViewLoadDeadline=Time.realtimeSinceStartup+30f;
            e.Message="Loading character view...";RequestVisualMap(e.PendingViewKey,true);WakePump(mapPump);
            if(initial)DrawLoadingEditor(p,e);else UpdateEditorStatus(p,e);
        }
        private void DrawLoadingEditor(BasePlayer p,Editor e)
        {
            if(e.LoadingUiOpen||!EditorAllowed(p,e))return;
            CancelPickerUi(e);CuiHelper.DestroyUi(p,EditorRoot);var c=new CuiElementContainer();
            c.Add(new CuiPanel{Image={Color=UiBackground},RectTransform={AnchorMin="0.31 0.40",AnchorMax="0.69 0.60"},CursorEnabled=true},"Overlay",EditorRoot);
            ThemeCard(c,EditorRoot,EditorRoot+".Loading.Card",0,0,1,1);
            ThemePanel(c,EditorRoot,EditorRoot+".Loading.Accent",0,.96f,1,1,UiAccent);
            c.Add(new CuiLabel{Text={Text=ThemeTitle(e.Remote?"ADMIN STUDIO":"CREATIVE STUDIO"),FontSize=16,Align=TextAnchor.MiddleCenter,Color=UiText},RectTransform={AnchorMin="0.04 0.65",AnchorMax="0.96 0.94"}},EditorRoot);
            c.Add(new CuiLabel{Text={Text="Loading character view...",FontSize=14,Align=TextAnchor.MiddleCenter,Color=UiMuted},RectTransform={AnchorMin="0.04 0.35",AnchorMax="0.96 0.65"}},EditorRoot);
            ThemeButton(c,EditorRoot,"CANCEL",Cmd(e,"close"),UiSecondary,.32f,.08f,.36f,.24f);
            SendUi(p,c);e.LoadingUiOpen=true;e.UiOpen=false;
        }
        private void PollVisualMaps()
        {
            if(stopping)return;
            if(loadingMap!=null&&loadingMap.IsCompleted)
            {
                var task=loadingMap;string key=loadingMapKey;int epoch=loadingMapEpoch;
                loadingMap=null;loadingMapKey=null;
                if(epoch==mapEpoch)
                {
                    long started=Stopwatch.GetTimestamp();
                    try
                    {
                        var map=task.GetAwaiter().GetResult();
                        if(map.Base==null)DecodeVisualMapPng(map); // Unsupported format fallback, main thread only.
                        if(map.TextureWarning!=null)PrintWarning("Textured mannequin "+key+": "+map.TextureWarning);
                        map.LastUse=++useClock;modelCache[key]=map;TrimCache();mapLoadCount++;
                    }
                    catch(Exception ex){mapFailures[key]=ex.GetBaseException().Message;mapLoadFailures++;PrintWarning("Visual map "+key+": "+mapFailures[key]);}
                    finally{long elapsed=Stopwatch.GetTimestamp()-started;mapMainTicks+=elapsed;mapMainMax=Math.Max(mapMainMax,elapsed);}
                }
                return; // Separate map publication and view completion into different polls.
            }
            // At most one view completion per poll, so multiple opens do not
            // build all their CUI in the same server frame.
            foreach(var e in FairSnapshot(mapScratch,editors.Values,ref mapCursor))
            {
                if(e.PendingViewKey==null)continue;
                var p=e.Player;
                if(!EditorAllowed(p,e)){CloseEditorSession(e);continue;}
                string key=e.PendingViewKey,error;VisualMap map;
                bool found=TryAcquireVisualMap(key,out map,out error);
                if(!found&&error==null){if(Time.realtimeSinceStartup<=e.ViewLoadDeadline)continue;error="Character view load timed out";}
                bool initial=e.InitialMapWait;
                // Do not substitute another geometry when a map is missing. Initial failures use the UV editor.
                e.PendingViewKey=null;e.InitialMapWait=false;e.LoadingUiOpen=false;
                if(!EditorReady(p,e)){CloseEditorSession(e);continue;}
                long started=Stopwatch.GetTimestamp();
                try
                {
                    if(!found){e.Message="Visual assets unavailable: "+error+". Use UV editor or /tsil cache warm after fixing the data.";if(initial)e.UiOpen=false;}
                    else if(initial||PreservePlacementBeforeSwitch(e))
                    {
                        int split=key.IndexOf('-');SetVisual(e,map,key.Substring(0,split),key.Substring(split+1));
                    }
                    DrawEditor(p,e);
                    if(!e.HasStage)ScheduleVisualPreview(p,e);
                }
                finally{long elapsed=Stopwatch.GetTimestamp()-started;openMainTicks+=elapsed;openMainMax=Math.Max(openMainMax,elapsed);openCount++;RecordLatency(viewLatency,elapsed);}
                return;
            }
            if(loadingMap!=null)return;
            while(mapQueue.Count>0)
            {
                string key=mapQueue[0];mapQueue.RemoveAt(0);
                if(FindVisualMap(key)!=null||mapFailures.ContainsKey(key))continue;
                string folder=visualMapFolder;bool managed=settings.EnableManagedPreviewPng;bool textured=settings.EnableTexturedMannequin;loadingMapKey=key;loadingMapEpoch=mapEpoch;cacheMisses++;
                try
                {
                    loadingMap=Task.Run(()=>{
                        long started=Stopwatch.GetTimestamp();
                        try{var map=ReadVisualMapData(folder,key);map.Base=DecodePreviewOnWorker(map.BasePng,VW,VH,1048576,managed);if(map.Base!=null){if(textured)TryLoadTexturedMannequin(map,folder,key);ThemeMapBackground(map);}return map;}
                        finally{Interlocked.Add(ref mapWorkerTicks,Stopwatch.GetTimestamp()-started);}
                    });
                }
                catch(Exception ex){loadingMapKey=null;mapFailures[key]=ex.GetBaseException().Message;mapLoadFailures++;PrintWarning("Visual map worker start failed: "+mapFailures[key]);break;}
                loadingMap.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                break;
            }
        }
        private static string Ms(long ticks)
        {return (ticks*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture);}
        private static void BuildIndex(VisualMap map,int[] project,int[] subpixel=null)
        {
            int n=VW*VH;map.Offsets=new int[n+1];
            for(int i=0;i<project.Length;i++)
            {
                int screen=project[i];if(screen<0)continue;int pick=map.Pick[screen];
                if(pick>=0&&(pick<VHead)==(i<VHead))map.Offsets[screen+1]++;
            }
            for(int i=1;i<=n;i++)map.Offsets[i]+=map.Offsets[i-1];
            map.Atlas=new int[map.Offsets[n]];if(subpixel!=null)map.SampleXY=new int[map.Atlas.Length];var cursor=(int[])map.Offsets.Clone();
            for(int i=0;i<project.Length;i++)
            {
                int screen=project[i];if(screen<0)continue;int pick=map.Pick[screen];
                if(pick>=0&&(pick<VHead)==(i<VHead))
                {
                    int j=cursor[screen]++;map.Atlas[j]=i;
                    if(subpixel!=null){int packed=subpixel[i];int sx=packed&65535,sy=(int)((uint)packed>>16);if(sx/64!=screen%VW||sy/64!=screen/VW)throw new InvalidDataException("Subpixel map coordinate mismatch.");map.SampleXY[j]=packed;}
                }
            }
            map.Hits=new List<HitCell>();
            for(int y=0;y<VH;y+=PickStep)for(int x=0;x<VW;x+=PickStep)
            {
                int x1=Math.Min(VW,x+PickStep),y1=Math.Min(VH,y+PickStep),best=-1;double dist=double.MaxValue;
                double cx=(x+x1)*.5,cy=(y+y1)*.5;
                for(int yy=y;yy<y1;yy++)for(int xx=x;xx<x1;xx++)if(map.Pick[yy*VW+xx]>=0){double d=(xx+.5-cx)*(xx+.5-cx)+(yy+.5-cy)*(yy+.5-cy);if(d<dist){dist=d;best=yy*VW+xx;}}
                if(best>=0)map.Hits.Add(new HitCell{X=x,Y=y,X1=x1,Y1=y1,Pick=best,Min=A((float)x/VW,1f-(float)y1/VH),Max=A((float)x1/VW,1f-(float)y/VH)});
            }
        }
        private void PerformanceCommand(BasePlayer p,string[] args)
        {
            if(!args[0].Equals("benchmark",StringComparison.OrdinalIgnoreCase)&&!CanModerate(p)){ChatReply(p,"Server performance diagnostics and cache management require "+AdminPerm+".");return;}
            if(args[0].Equals("cache",StringComparison.OrdinalIgnoreCase)&&args.Length==2)
            {
                if(args[1].Equals("clear",StringComparison.OrdinalIgnoreCase)){mapEpoch++;mapQueue.Clear();mapFailures.Clear();modelCache.Clear();ChatReply(p,"Cache cleared; open editors retain their maps. /tsil cache warm queues the two default front views.");return;}
                if(args[1].Equals("warm",StringComparison.OrdinalIgnoreCase)){mapFailures.Clear();QueueAllVisualMaps();ChatReply(p,"Visual map warmup queued; /tsil perf shows progress.");return;}
            }
            if(args[0].Equals("benchmark",StringComparison.OrdinalIgnoreCase))
            {
                Editor ed;if(!editors.TryGetValue(p.userID,out ed)||ed.Visual==null||ed.VX<0){ChatReply(p,"Open the visual editor and select a position first. Benchmark reports actual indexed candidate counts, not simulated FPS.");return;}
                double half=36.0*ed.Scale/100*(Math.Abs(Math.Cos(ed.Rotation*Math.PI/180))+Math.Abs(Math.Sin(ed.Rotation*Math.PI/180)));
                int x0=Math.Max(0,(int)Math.Floor(ed.VX+ed.X-half)),x1=Math.Min(VW-1,(int)Math.Ceiling(ed.VX+ed.X+half));
                int y0=Math.Max(0,(int)Math.Floor(ed.VY+ed.Y-half)),y1=Math.Min(VH-1,(int)Math.Ceiling(ed.VY+ed.Y+half));
                long count=0;for(int y=y0;y<=y1;y++)if(x1>=x0)count+=ed.Visual.Offsets[y*VW+x1+1]-ed.Visual.Offsets[y*VW+x0];
                ChatReply(p,"Conservative candidate bound: "+count+"; old full scan: "+(RegionIndex(ed.Area)==0?VHead:VBody)+" atlas pixels. Bound includes both regions; rotation further clips it.");return;
            }
            long renders=Interlocked.Read(ref renderCount),ticks=Interlocked.Read(ref renderTicks);
            ChatReply(p,"Profile: "+settings.PerformanceProfile+"; preview debounce: "+debounceMs+" ms; workers: "+Volatile.Read(ref workerCount)+"/"+workerLimit+"; cached maps: "+modelCache.Count+" ("+(CacheBytes()/1048576.0).ToString("0.0",CultureInfo.InvariantCulture)+" MiB / "+cacheMiB+" MiB); hits/misses: "+cacheHits+"/"+cacheMisses+"; editors: "+editors.Count+"; completed renders: "+renders+"; mean worker ms: "+(renders==0?0:ticks*1000.0/Stopwatch.Frequency/renders).ToString("0.00",CultureInfo.InvariantCulture)+"; candidate pixels: "+Interlocked.Read(ref candidateCount)+"; decode ms total: "+(mainDecodeTicks*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; export ms total: "+(Interlocked.Read(ref encodeTicks)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; CUI payload: "+uiBytes+" bytes / "+uiMessages+" updates (excludes image transfers).");
            ChatReply(p,"Map loads: "+mapLoadCount+"; failed: "+mapLoadFailures+"; queued: "+mapQueue.Count+"; active: "+(loadingMapKey??"none")+"; map worker total ms: "+Ms(Interlocked.Read(ref mapWorkerTicks))+"; main publish total/max ms: "+Ms(mapMainTicks)+"/"+Ms(mapMainMax)+"; view completions: "+openCount+"; view main total/max ms: "+Ms(openMainTicks)+"/"+Ms(openMainMax));
            ChatReply(p,"CUI main total/max ms: "+Ms(uiMainTicks)+"/"+Ms(uiMainMax)+"; base previews: "+basePreviewCount+"; base capture main total/max ms: "+Ms(baseCaptureTicks)+"/"+Ms(baseCaptureMax)+"; base preview worker total ms: "+Ms(Interlocked.Read(ref baseWorkerTicks)));
            ChatReply(p,"CUI JSON total/max ms: "+Ms(uiJsonTicks)+"/"+Ms(uiJsonMax)+"; publish total/max ms: "+Ms(uiPublishTicks)+"/"+Ms(uiPublishMax)+"; groups updated/skipped: "+uiControlUpdated+"/"+uiControlSkipped+"; status skips: "+uiStatusSkipped);
            ChatReply(p,"Picker batches/buttons: "+pickerBatches+"/"+pickerButtons+"; template hits/misses: "+pickerHits+"/"+pickerMisses+"; pending editors: "+pickerQueue.Count+"; geometry total/max ms: "+Ms(pickerGeometryTicks)+"/"+Ms(pickerGeometryMax)+"; batch main max ms: "+Ms(pickerBatchMax)+"; cap: "+settings.PickerButtonsPerFrame);
            ChatReply(p,"Library main total/max ms: "+Ms(libraryTicks)+"/"+Ms(libraryMax)+"; operations: "+libraryOperations+"; open libraries: "+libraryUis.Count);
            ChatReply(p,"Library preview reads/renders: "+libraryPreviewReads+"/"+libraryPreviewRenders+"; decode total/max ms: "+Ms(libraryPreviewDecodeTicks)+"/"+Ms(libraryPreviewDecodeMax)+"; worker total ms: "+Ms(Interlocked.Read(ref libraryPreviewWorkerTicks)));
            ReportIdlePerformance(p);
            ReportLatency(p);
            ChatReply(p,"Library cached previews: "+libraryPreviewCache.Count+"; bytes: "+libraryCacheBytes+"; hits/misses: "+libraryCacheHits+"/"+libraryCacheMisses+"; I/O pending/completed/cancelled: "+libraryIo.Count+"/"+libraryIoCompleted+"/"+libraryIoCancelled+"; I/O worker total ms: "+Ms(Interlocked.Read(ref libraryIoWorkerTicks))+"; publish max ms: "+Ms(libraryIoPublishMax));
        }
        private static VisualMap ReadVisualMapData(string folder,string key)
        {
            string stem=Path.Combine(folder,key);
            var map=new VisualMap();
            using(var file=File.OpenRead(stem+".map.gz"))
            using(var zip=new System.IO.Compression.GZipStream(file,System.IO.Compression.CompressionMode.Decompress))
            using(var r=new BinaryReader(zip))
            {
                int magic=r.ReadInt32();
                if((magic!=0x54534135&&magic!=0x54534136)||r.ReadInt32()!=VW||r.ReadInt32()!=VH||r.ReadInt32()!=VHead+VBody)throw new Exception("Invalid visual map header.");
                if(IsOrbitView(key.Substring(key.IndexOf('-')+1))!=(magic==0x54534136))throw new InvalidDataException("Unexpected map generation for this view.");
                map.Pick=ReadMapInts(r,VW*VH);var project=ReadMapInts(r,VHead+VBody);var subpixel=magic==0x54534136?ReadMapInts(r,VHead+VBody):null;
                if(zip.ReadByte()!=-1)throw new Exception("Unexpected visual map data.");
                foreach(int at in map.Pick)if(at < -1 || at>=VHead+VBody)throw new Exception("Invalid pick index.");
                foreach(int at in project)if(at < -1 || at>=VW*VH)throw new Exception("Invalid projection index.");
                BuildIndex(map,project,subpixel);
            }
            // Asset bytes are read in the worker, with a bounded file size.
            using(var png=File.OpenRead(stem+".png"))
            using(var reader=new BinaryReader(png))
            {
                if(png.Length<24||png.Length>1048576)throw new InvalidDataException("Invalid mannequin PNG length.");
                map.BasePng=reader.ReadBytes((int)png.Length);
                if(map.BasePng.Length!=png.Length)throw new EndOfStreamException();
            }
            return map;
        }
        // Restricted managed decoder for preview pixels only. Unsupported formats,
        // colour profiles, transparency chunks, interlace and malformed streams fall
        // back to the original Unity decode on the main thread. Never used to apply
        // or validate a tattoo for storage. No platform-specific image library.
        private static Color32[] TryDecodePreviewPng(byte[] png,int w,int h,int cap)
        {
            if(png==null||png.Length<57||png.Length>cap||!LooksLikePng(png)||w<1||h<1||w>2048||h>1024)return null;
            if(Read32(png,8)!=13||Read32(png,12)!=0x49484452||Read32(png,16)!=(uint)w||Read32(png,20)!=(uint)h||png[24]!=8||png[26]!=0||png[27]!=0||png[28]!=0)return null;
            int channels=png[25]==6?4:png[25]==2?3:0;if(channels==0)return null;
            try
            {
                using(var compressed=new MemoryStream())
                {
                    bool ended=false,idat=false,closedIdat=false;int pos=8,chunks=0;
                    while(pos<=png.Length-12)
                    {
                        if(++chunks>8192)return null;
                        uint n=Read32(png,pos),type=Read32(png,pos+4);
                        if(n>(uint)(png.Length-pos-12))return null;
                        int len=(int)n,at=pos+8;
                        if(Crc(png,pos+4,len+4)!=Read32(png,at+len))return null;
                        if(type==0x49484452){if(pos!=8||len!=13)return null;}
                        else if(type==0x49444154){if(closedIdat)return null;idat=true;compressed.Write(png,at,len);}
                        else if(type==0x49454e44){if(!idat||len!=0||at+4!=png.Length)return null;ended=true;break;}
                        // Only metadata with no effect on decoded pixel values is accepted.
                        else if(type==0x74455874||type==0x7a545874||type==0x69545874||type==0x70485973||type==0x74494d45){if(idat)closedIdat=true;}
                        else return null;
                        pos+=len+12;
                    }
                    if(!ended||compressed.Length<6)return null;
                    byte[] z=compressed.ToArray();int cmf=z[0],flg=z[1];
                    if((cmf&15)!=8||(cmf>>4)>7||((cmf<<8)+flg)%31!=0||(flg&32)!=0)return null;
                    int stride=w*channels;var result=new Color32[w*h];var row=new byte[stride];var prev=new byte[stride];uint aa=1,ab=0;
                    using(var input=new MemoryStream(z,2,z.Length-6,false))
                    using(var deflate=new DeflateStream(input,System.IO.Compression.CompressionMode.Decompress))
                    {
                        for(int y=0;y<h;y++)
                        {
                            int filter=deflate.ReadByte();if(filter<0||filter>4)return null;
                            aa+=(uint)filter;ab+=aa;aa%=65521;ab%=65521;
                            int read=0;while(read<stride){int got=deflate.Read(row,read,stride-read);if(got<=0)return null;read+=got;}
                            // Verify Adler-32 on filtered bytes before reversing filters.
                            for(int i=0;i<stride;){int end=Math.Min(i+5552,stride);while(i<end){aa+=row[i++];ab+=aa;}aa%=65521;ab%=65521;}
                            for(int i=0;i<stride;i++)
                            {
                                int left=i>=channels?row[i-channels]:0,up=prev[i],ul=i>=channels?prev[i-channels]:0;
                                int add=filter==0?0:filter==1?left:filter==2?up:filter==3?(left+up)/2:PaethPreview(left,up,ul);
                                row[i]=unchecked((byte)(row[i]+add));
                            }
                            int dst=(h-1-y)*w;for(int x=0,i=0;x<w;x++,i+=channels)result[dst+x]=new Color32(row[i],row[i+1],row[i+2],channels==4?row[i+3]:(byte)255);
                            var swap=prev;prev=row;row=swap;
                        }
                        if(deflate.ReadByte()!=-1)return null;
                    }
                    if(((ab<<16)|aa)!=Read32(z,z.Length-4))return null;
                    return result;
                }
            }
            catch(InvalidDataException){return null;}
            catch(IOException){return null;}
            catch(ArgumentException){return null;}
        }
        private static int PaethPreview(int a,int b,int c)
        {int p=a+b-c,pa=Math.Abs(p-a),pb=Math.Abs(p-b),pc=Math.Abs(p-c);return pa<=pb&&pa<=pc?a:pb<=pc?b:c;}
        private Color32[] DecodePreviewOnWorker(byte[] raw,int w,int h,int cap,bool enabled)
        {
            if(raw==null)return null;
            if(raw.Length==0)return new Color32[w*h];
            if(!enabled){Interlocked.Increment(ref managedDecodeFallback);return null;}
            long start=Stopwatch.GetTimestamp();
            try{var pixels=TryDecodePreviewPng(raw,w,h,cap);if(pixels==null)Interlocked.Increment(ref managedDecodeFallback);else Interlocked.Increment(ref managedDecodeCount);return pixels;}
            finally{Interlocked.Add(ref managedDecodeTicks,Stopwatch.GetTimestamp()-start);}
        }
        private sealed class PreviewDecodedPair {public Color32[] Head,Body;}
        private Color32[] CachedPreviewRegion(Editor e,uint crc,int region)
        {
            if(crc==0)return region==0?blankHead:blankBody;
            return region==0?(e.CachedHeadCrc==crc?e.CachedHead:null):(e.CachedBodyCrc==crc?e.CachedBody:null);
        }
        private void RememberPreviewRegion(Editor e,uint crc,int region,Color32[] pixels)
        {
            if(pixels==null)return;
            if(crc==0)
            {
                if(region==0){if(blankHead==null)blankHead=pixels;if(e!=null)e.CachedHead=null;}
                else{if(blankBody==null)blankBody=pixels;if(e!=null)e.CachedBody=null;}
                return;
            }
            if(e==null)return;
            if(region==0){e.CachedHead=pixels;e.CachedHeadCrc=crc;}
            else{e.CachedBody=pixels;e.CachedBodyCrc=crc;}
        }
        private PreviewDecodedPair DecodePreviewPair(byte[] head,byte[] body,Color32[] cachedHead,Color32[] cachedBody,bool enabled)
        {
            return new PreviewDecodedPair{Head=cachedHead??DecodePreviewOnWorker(head,512,512,NativeLimit(0),enabled),Body=cachedBody??DecodePreviewOnWorker(body,2048,1024,NativeLimit(1),enabled)};
        }
        private static void DecodeVisualMapPng(VisualMap map)
        {
            Texture2D t=null;
            try{t=new Texture2D(2,2,TextureFormat.RGBA32,false);if(!t.LoadImage(map.BasePng,false)||t.width!=VW||t.height!=VH)throw new Exception("Invalid mannequin PNG.");map.Base=t.GetPixels32();}
            finally{if(t!=null)UnityEngine.Object.Destroy(t);}
            ThemeMapBackground(map);
        }
        // Optional preview-only texture pack; never changes Pick, Offsets, Atlas or native output.
        // Called on the existing map worker, with a bounded file read and no Unity API calls.
        private static void TryLoadTexturedMannequin(VisualMap map,string folder,string key)
        {
            try
            {
                string path=Path.Combine(folder,"textured",key+".png");
                if(!File.Exists(path))return;
                byte[] raw;
                using(var fs=File.OpenRead(path))using(var r=new BinaryReader(fs))
                {
                    if(fs.Length<57||fs.Length>1048576)throw new InvalidDataException("Invalid optional PNG length.");
                    raw=r.ReadBytes((int)fs.Length);
                    if(raw.Length!=fs.Length)throw new EndOfStreamException();
                }
                var pixels=TryDecodePreviewPng(raw,VW,VH,1048576);
                if(pixels==null)throw new InvalidDataException("Unsupported optional PNG format.");
                var shade=new byte[map.Base.Length];
                for(int i=0;i<shade.Length;i++)shade[i]=map.Base[i].r;
                map.TattooShade=shade;map.Base=pixels;map.BasePng=raw;
            }
            catch(Exception ex){map.TextureWarning=ex.GetBaseException().Message+"; original view retained.";}
        }
        private static void ThemeMapBackground(VisualMap map)
        {
            bool changed=false;
            for(int i=0;i<map.Pick.Length;i++)
            {
                if(map.Pick[i]>=0)continue;
                int dst=(VH-1-i/VW)*VW+i%VW;Color32 px=map.Base[dst];
                if(px.r!=25||px.g!=31||px.b!=38||px.a!=255)continue;
                map.Base[dst]=new Color32(33,29,25,255);changed=true;
            }
            if(changed)map.BasePng=null;
        }
        private static int[] ReadMapInts(BinaryReader r,int count)
        {
            byte[] b=r.ReadBytes(count*4);if(b.Length!=count*4)throw new EndOfStreamException();int[] a=new int[count];
            if(BitConverter.IsLittleEndian)Buffer.BlockCopy(b,0,a,0,b.Length);else for(int i=0;i<count;i++)a[i]=b[i*4]|b[i*4+1]<<8|b[i*4+2]<<16|b[i*4+3]<<24;return a;
        }
        private void SetVisual(Editor e,VisualMap map,string gender,string view)
        {
            Invalidate(e);ReleasePreview(e);e.Visual=map;e.Gender=gender;e.Side=view;e.VX=e.VY=-1;e.X=e.Y=0;e.UiOpen=false;int n=e.LayerRegion<0?1:e.LayerRegion;e.Name=n==0?"head":"body";e.Area=new Region{Texture=e.Name,Width=WidthFor(n),Height=HeightFor(n)};e.Message="Click a location on the body, then load an image or press Preview.";
        }
        private static Color32[] MakeBodyPreview(VisualMap map,Color32[] head,Color32[] body)
        {
            var result=(Color32[])map.Base.Clone();
            for(int i=0;i<map.Pick.Length;i++)
            {
                int at=map.Pick[i];if(at<0)continue;Color32 p=at<VHead?head[at]:body[at-VHead];if(p.a==0)continue;
                int dst=(VH-1-i/VW)*VW+i%VW;Color32 b=result[dst];float a=p.a/255f;float shade=(map.TattooShade==null?b.r:map.TattooShade[dst])/255f;
                result[dst]=new Color32(ToByte(b.r*(1-a)+p.r*a*shade),ToByte(b.g*(1-a)+p.g*a*shade),ToByte(b.b*(1-a)+p.b*a*shade),255);
            }return result;
        }
        private void StoreEditorPreview(Editor e,byte[] bytes)
        {
            if(CommunityEntity.ServerInstance==null||CommunityEntity.ServerInstance.net==null)throw new Exception("CUI image storage unavailable.");
            var id=CommunityEntity.ServerInstance.net.ID;uint crc=FileStorage.ComputeCrc(bytes);if(crc==0)throw new Exception("Invalid preview CRC.");
            uint existing=FileStorage.server.GetCrc(id,(ulong)crc);if(existing!=0&&existing!=crc)throw new Exception("Preview storage slot collision.");
            if(existing==0){FileStorage.server.StoreByCrc(id,FileStorage.Type.png,bytes);e.OwnPreview=true;}
            e.PreviewEntity=id;e.PreviewCrc=crc;
        }
        private sealed class BasePreviewWork
        {
            public Task<byte[]> Task;
            public Task<PreviewDecodedPair> Decode;
            public Job Cancel;
            public VisualMap Map;
            public uint Head,Body;
            public int Revision,Left,Top,Width,Height,Phase;
            public byte[] RawHead,RawBody;
            public Color32[] HeadPixels,BodyPixels;
        }
        private void CancelBasePreview(Editor e)
        {
            e.BasePreviewWanted=false;
            if(e.BasePreview!=null){e.BasePreview.Cancel.Cancelled=true;e.BasePreview=null;}
        }
        private void EnsureBodyPreview(BasePlayer p,Editor e)
        {
            if(e.Visual==null||e.PreviewCrc!=0||e.FailedBaseRevision==e.VisualRevision){e.BasePreviewWanted=false;return;}
            if(e.Busy||e.RenderJob!=null||e.PendingViewKey!=null||e.PreviewTimer!=null||e.PendingRender||e.HasStage||e.ApplyQueued)return;
            // DrawEditor never reads native texture bytes or decodes them now.
            e.BasePreviewWanted=true;WakePump(basePump);
        }
        private bool BasePreviewCurrent(Editor e,BasePreviewWork work,BasePlayer target)
        {
            return !work.Cancel.Cancelled&&target!=null&&e.PendingViewKey==null&&e.Visual==work.Map&&e.VisualRevision==work.Revision&&e.PreviewCrc==0&&!e.HasStage&&!e.Busy&&e.RenderJob==null&&e.PreviewTimer==null&&!e.PendingRender&&!e.ApplyQueued&&target.tattooHeadCrc==work.Head&&target.tattooBodyCrc==work.Body&&CropLeft(e)==work.Left&&CropTop(e)==work.Top&&CropWidth(e)==work.Width&&CropHeight(e)==work.Height;
        }
        private void AdvanceBasePreview(Editor e,BasePlayer target,BasePreviewWork work)
        {
            // One capture, decode publication, fallback, render start or image
            // publication per poll. All FileStorage and Unity calls stay on main.
            if(work.Phase==0)
            {
                if(work.Head==0&&work.Body==0){work.Phase=5;return;}
                work.HeadPixels=CachedPreviewRegion(e,work.Head,0);
                if(work.HeadPixels==null)work.RawHead=Existing(target,0);
                work.Phase=1;return;
            }
            if(work.Phase==1)
            {
                work.BodyPixels=CachedPreviewRegion(e,work.Body,1);
                if(work.BodyPixels==null)work.RawBody=Existing(target,1);
                work.Phase=2;return;
            }
            if(work.Phase==2)
            {
                if(work.HeadPixels!=null&&work.BodyPixels!=null){work.Phase=5;return;}
                if(Volatile.Read(ref workerCount)>=workerLimit)return;
                var rh=work.RawHead;var rb=work.RawBody;var ch=work.HeadPixels;var cb=work.BodyPixels;bool enabled=settings.EnableManagedPreviewPng;var cancel=work.Cancel;
                Interlocked.Increment(ref workerCount);
                try{work.Decode=Task.Run(()=>{try{return cancel.Cancelled?null:DecodePreviewPair(rh,rb,ch,cb,enabled);}finally{Interlocked.Decrement(ref workerCount);}});}
                catch{Interlocked.Decrement(ref workerCount);throw;}
                work.Decode.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);work.Phase=3;return;
            }
            if(work.Phase==3)
            {
                if(!work.Decode.IsCompleted)return;
                var decoded=work.Decode.GetAwaiter().GetResult();work.Decode=null;if(decoded==null)throw new InvalidDataException("Preview decode cancelled.");
                work.HeadPixels=decoded.Head;work.BodyPixels=decoded.Body;
                if(work.HeadPixels!=null)work.RawHead=null;
                if(work.BodyPixels!=null)work.RawBody=null;
                work.Phase=4;return;
            }
            if(work.Phase==4)
            {
                if(work.HeadPixels==null){long tick=Stopwatch.GetTimestamp();try{work.HeadPixels=DecodeExistingRaw(work.RawHead,0);}finally{mainDecodeTicks+=Stopwatch.GetTimestamp()-tick;}return;}
                if(work.BodyPixels==null){long tick=Stopwatch.GetTimestamp();try{work.BodyPixels=DecodeExistingRaw(work.RawBody,1);}finally{mainDecodeTicks+=Stopwatch.GetTimestamp()-tick;}return;}
                work.RawHead=null;work.RawBody=null;
                // Preserve the existing CRC-keyed cache for subsequent edit renders.
                RememberPreviewRegion(e,work.Head,0,work.HeadPixels);RememberPreviewRegion(e,work.Body,1,work.BodyPixels);
                work.Phase=5;return;
            }
            if(work.Phase==5)
            {
                if(work.Head==0&&work.Body==0&&work.Left==0&&work.Top==0&&work.Width==VW&&work.Height==VH&&work.Map.BasePng!=null)
                {PublishBasePreview(e,work,work.Map.BasePng);return;}
                if(Volatile.Read(ref workerCount)>=workerLimit)return;
                var map=work.Map;var head=work.HeadPixels;var body=work.BodyPixels;var cancel=work.Cancel;
                int left=work.Left,top=work.Top,w=work.Width,h=work.Height;
                Interlocked.Increment(ref workerCount);
                try{work.Task=Task.Run(()=>{long tick=Stopwatch.GetTimestamp();try{if(cancel.Cancelled)return null;var image=head==null?map.Base:MakeBodyPreview(map,head,body);return cancel.Cancelled?null:EncodeManagedPng(CropPreview(image,left,top,w,h),w,h,cancel);}finally{Interlocked.Add(ref baseWorkerTicks,Stopwatch.GetTimestamp()-tick);Interlocked.Decrement(ref workerCount);}});}
                catch{Interlocked.Decrement(ref workerCount);throw;}
                work.Task.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);work.Phase=6;return;
            }
            if(work.Phase==6&&work.Task.IsCompleted)
            {
                byte[] bytes=work.Task.GetAwaiter().GetResult();if(bytes==null)throw new InvalidDataException("Preview cancelled.");
                PublishBasePreview(e,work,bytes);
            }
        }
        private void PublishBasePreview(Editor e,BasePreviewWork work,byte[] bytes)
        {
            long tick=Stopwatch.GetTimestamp();
            try
            {
                if(work.Head==0&&work.Body==0&&work.Left==0&&work.Top==0&&work.Width==VW&&work.Height==VH&&work.Map.BasePng==null){work.Map.BasePng=bytes;TrimCache();}
                StoreEditorPreview(e,bytes);e.PreviewHead=work.Head;e.PreviewBody=work.Body;e.PreviewSnapshot=true;basePreviewCount++;e.BasePreviewWanted=false;e.BasePreview=null;
                if(e.UiOpen){UpdatePreviewUi(e.Player,e);UpdateEditorStatus(e.Player,e);}
            }
            finally{long elapsed=Stopwatch.GetTimestamp()-tick;basePublishTicks+=elapsed;basePublishMax=Math.Max(basePublishMax,elapsed);RecordLatency(basePublishLatency,elapsed);}
        }
        private void PollBasePreviews()
        {
            if(stopping)return;
            foreach(var e in FairSnapshot(baseScratch,editors.Values,ref baseCursor))
            {
                if(e.BasePreview==null&&!e.BasePreviewWanted)continue;
                if(!EditorAllowed(e.Player,e)){CloseEditorSession(e);continue;}
                if(e.PendingViewKey!=null||!EditorReady(e.Player,e)){CancelBasePreview(e);continue;}
                var target=EditTarget(e);var work=e.BasePreview;
                if(work!=null&&!BasePreviewCurrent(e,work,target)){CancelBasePreview(e);EnsureBodyPreview(e.Player,e);continue;}
                if(work==null)
                {
                    if(target==null||e.Visual==null||e.PreviewCrc!=0||e.FailedBaseRevision==e.VisualRevision){e.BasePreviewWanted=false;continue;}
                    if(e.Busy||e.RenderJob!=null||e.PreviewTimer!=null||e.PendingRender||e.HasStage||e.ApplyQueued){e.BasePreviewWanted=false;continue;}
                    e.BasePreview=work=new BasePreviewWork{Cancel=new Job(),Map=e.Visual,Head=target.tattooHeadCrc,Body=target.tattooBodyCrc,Revision=e.VisualRevision,Left=CropLeft(e),Top=CropTop(e),Width=CropWidth(e),Height=CropHeight(e)};
                    if(work.Head==0&&work.Body==0)work.Phase=5;
                    else
                    {
                        work.HeadPixels=CachedPreviewRegion(e,work.Head,0);work.BodyPixels=CachedPreviewRegion(e,work.Body,1);
                        if(work.HeadPixels!=null&&work.BodyPixels!=null)work.Phase=5;
                    }
                    e.BasePreviewWanted=false;
                }
                if(work.Phase==3&&!work.Decode.IsCompleted||work.Phase==6&&!work.Task.IsCompleted)continue;
                bool cachedBlank=work.Phase==5&&work.Head==0&&work.Body==0&&work.Left==0&&work.Top==0&&work.Width==VW&&work.Height==VH&&work.Map.BasePng!=null;
                if((work.Phase==2||work.Phase==5&&!cachedBlank)&&Volatile.Read(ref workerCount)>=workerLimit)continue;
                int phase=work.Phase;long tick=Stopwatch.GetTimestamp();
                try{AdvanceBasePreview(e,target,work);}
                catch(Exception ex){CancelBasePreview(e);e.FailedBaseRevision=e.VisualRevision;e.Message="Body preview failed: "+ex.GetBaseException().Message;if(e.UiOpen){UpdatePreviewUi(e.Player,e);UpdateEditorStatus(e.Player,e);}}
                finally{if(phase<=4){long elapsed=Stopwatch.GetTimestamp()-tick;baseCaptureTicks+=elapsed;baseCaptureMax=Math.Max(baseCaptureMax,elapsed);baseCaptureOps++;RecordLatency(baseCaptureLatency,elapsed);}}
                break;
            }
        }
        private const string PickerTokenMarker="TSA_PICKER_SESSION_TOKEN";
        private const string PickerRevisionMarker="TSA_PICKER_VIEW_REVISION";
        private sealed class PickerDelivery
        {
            public Editor Editor;
            public VisualMap Map;
            public List<HitCell> Hits;
            public int Revision,Next;
            public bool FullView;
        }
        private readonly List<PickerDelivery> pickerQueue=new List<PickerDelivery>();
        private int pickerLastFrame=-1;
        private List<HitCell> GetPickerHits(Editor e)
        {
            if(e.Zoom==100)return e.Visual.Hits;
            var hits=new List<HitCell>();
            int left=CropLeft(e),top=CropTop(e),w=CropWidth(e),h=CropHeight(e);
            // Finer hit targets at higher zoom; map indices are still native 320x512.
            int step=e.Zoom>=200?Math.Max(2,PickStep*100/e.Zoom):PickStep;
            for(int y=top;y<top+h;y+=step)for(int x=left;x<left+w;x+=step)
            {
                int x1=Math.Min(x+step,left+w),y1=Math.Min(y+step,top+h),best=-1;double distance=double.MaxValue;
                double cx=(x+x1)*.5,cy=(y+y1)*.5;
                for(int yy=y;yy<y1;yy++)for(int xx=x;xx<x1;xx++)
                {int i=yy*VW+xx;if(e.Visual.Pick[i]<0)continue;double d=(xx+.5-cx)*(xx+.5-cx)+(yy+.5-cy)*(yy+.5-cy);if(d<distance){best=i;distance=d;}}
                if(best<0)continue;
                hits.Add(new HitCell{Pick=best,Min=A((float)(x-left)/w,1f-(float)(y1-top)/h),Max=A((float)(x1-left)/w,1f-(float)(y-top)/h)});
            }
            return hits;
        }
        private void CancelPickerUi(Editor e)
        {
            pickerQueue.RemoveAll(w=>w.Editor==e);
            e.PickerPending=false;e.PickerReady=false;e.PickerRevision++;
        }
        private void QueuePickerUi(Editor e)
        {
            if(e.Visual==null)return;
            long started=Stopwatch.GetTimestamp();
            var hits=GetPickerHits(e);
            long elapsed=Stopwatch.GetTimestamp()-started;pickerGeometryTicks+=elapsed;pickerGeometryMax=Math.Max(pickerGeometryMax,elapsed);
            if(hits.Count==0){e.PickerReady=true;return;}
            e.PickerPending=true;e.PickerReady=false;
            pickerQueue.Add(new PickerDelivery{Editor=e,Map=e.Visual,Hits=hits,Revision=e.PickerRevision,FullView=e.Zoom==100});WakePump(pickerPump);
        }
        private string BuildPickerTemplate(List<HitCell> hits,int first,int count)
        {
            var c=new CuiElementContainer();
            for(int i=first;i<first+count;i++)
            {
                var hit=hits[i];string pick=hit.Pick.ToString(CultureInfo.InvariantCulture);
                c.Add(new CuiElement{Parent="TSA.Picker",Name="TSA.Pick."+pick,Components={
                    new CuiButtonComponent{Color="0 0 0 0",Command=EditorCommand+PickerTokenMarker+" pick "+pick+" "+PickerRevisionMarker},
                    new CuiRectTransformComponent{AnchorMin=hit.Min,AnchorMax=hit.Max}}});
            }
            return SerializeUi(c);
        }
        private void PollPickerUi()
        {
            if(stopping||pickerQueue.Count==0||pickerLastFrame==Time.frameCount)return;
            int remaining=pickerQueue.Count;
            while(remaining-->0&&pickerQueue.Count>0)
            {
                var work=pickerQueue[0];pickerQueue.RemoveAt(0);var e=work.Editor;var p=e.Player;
                if(e.Closed||!e.UiOpen||e.PickerRevision!=work.Revision||e.Visual!=work.Map||e.UiMap!=work.Map||e.UiZoom!=e.Zoom||e.UiZoomX!=e.ZoomX||e.UiZoomY!=e.ZoomY)continue;
                if(!EditorAllowed(p,e)){CloseEditorSession(e);continue;}
                // Do not add buttons to an old view while a view switch is pending.
                // Preserve the queue on a failed switch so the old view can finish.
                if(e.PendingViewKey!=null){pickerQueue.Add(work);continue;}
                pickerLastFrame=Time.frameCount;
                long started=Stopwatch.GetTimestamp();
                try
                {
                    int count=Math.Min(settings.PickerButtonsPerFrame,work.Hits.Count-work.Next);
                    string template;
                    if(work.FullView&&work.Map.PickerTemplates.TryGetValue(work.Next,out template))pickerHits++;
                    else
                    {
                        pickerMisses++;template=BuildPickerTemplate(work.Hits,work.Next,count);
                        if(work.FullView){work.Map.PickerTemplates[work.Next]=template;work.Map.PickerTemplateBytes+=template.Length*2L+96;TrimCache();}
                    }
                    // Only server-generated hex tokens and integer revisions are substituted.
                    string json=template.Replace(PickerTokenMarker,e.Token).Replace(PickerRevisionMarker,work.Revision.ToString(CultureInfo.InvariantCulture));
                    PublishUi(p,json);pickerBatches++;pickerButtons+=count;work.Next+=count;
                    if(work.Next<work.Hits.Count)pickerQueue.Add(work);
                    else {e.PickerPending=false;e.PickerReady=true;}
                }
                catch(Exception ex)
                {
                    e.PickerPending=false;e.PickerReady=false;e.Message="Placement controls failed. Reopen /tsil gui to retry.";
                    PrintWarning("Picker delivery failed: "+ex.GetBaseException().Message);
                }
                finally{long elapsed=Stopwatch.GetTimestamp()-started;pickerBatchMax=Math.Max(pickerBatchMax,elapsed);uiMainTicks+=elapsed;uiMainMax=Math.Max(uiMainMax,elapsed);}
                if(!e.PickerPending)UpdateEditorStatus(p,e);
                return; // Global limit: never deliver a second picker batch in this frame.
            }
        }
        private Color32[] ProjectTattoo(Color32[] dst,int region,VisualMap map,Color32[] src,int sw,int sh,int px,int py,int scale,int rot,int opacity,string mode,bool clear,Job cancel,bool flipX=false,bool flipY=false)
        {
            double box=72*scale/100.0,sx=clear?1:box/sw,sy=clear?1:box/sh;
            if(!clear&&mode!="stretch")sx=sy=mode=="crop"?Math.Max(sx,sy):Math.Min(sx,sy);
            double a=rot*Math.PI/180,co=Math.Cos(a),si=Math.Sin(a);int offset=region==0?0:VHead;
            double bound=box*.5*(Math.Abs(co)+Math.Abs(si));
            int x0=Math.Max(0,(int)Math.Floor(px-bound)),x1=Math.Min(VW-1,(int)Math.Ceiling(px+bound));
            int y0=Math.Max(0,(int)Math.Floor(py-bound)),y1=Math.Min(VH-1,(int)Math.Ceiling(py+bound));
            long candidates=0;int samples=clear?1:SampleCount(sx,sy);float op=opacity/100f;
            for(int y=y0;y<=y1;y++)
            {
                if(cancel.Cancelled)return null;
                for(int x=x0;x<=x1;x++)
                {
                    int screen=y*VW+x,begin=map.Offsets[screen],end=map.Offsets[screen+1];
                    if(begin==end||(map.Pick[screen]<VHead)!=(region==0))continue;
                    candidates+=end-begin;
                    if(map.SampleXY!=null)
                    {
                        // Approximate the local native texel footprint instead of filtering a full GUI pixel.
                        double footprint=Math.Max(.08,Math.Min(1.0,1.0/Math.Sqrt(end-begin)));
                        int nSamples=clear?1:Math.Max(1,Math.Min(4,(int)Math.Ceiling(footprint/Math.Max(.0001,Math.Min(sx,sy)))));
                        for(int j=begin;j<end;j++)
                        {
                            int packed=map.SampleXY[j],i=map.Atlas[j]-offset;
                            double ax=((packed&65535)+.5)/64.0-px,ay=(((uint)packed>>16)+.5)/64.0-py;
                            double tx=co*ax+si*ay,ty=-si*ax+co*ay;
                            if(Math.Abs(tx)>box*.5+.71||Math.Abs(ty)>box*.5+.71)continue;
                            if(clear){if(Math.Abs(tx)<=box*.5&&Math.Abs(ty)<=box*.5)dst[i]=new Color32(0,0,0,0);continue;}
                            float aa=0,ar=0,ag=0,ab=0;
                            SampleTransform(src,sw,sh,tx,ty,co,si,sx,sy,op,flipX,flipY,box*.5,nSamples,ref aa,ref ar,ref ag,ref ab,footprint);
                            if(aa<.001f)continue;Color32 old=dst[i];float baseAlpha=old.a*(1-aa/255f),outAlpha=aa+baseAlpha;
                            dst[i]=new Color32(ToByte((ar+baseAlpha*old.r)/outAlpha),ToByte((ag+baseAlpha*old.g)/outAlpha),ToByte((ab+baseAlpha*old.b)/outAlpha),ToByte(outAlpha));
                        }
                        continue;
                    }
                    double dx=x+.5-px,dy=y+.5-py,rx=co*dx+si*dy,ry=-si*dx+co*dy;
                    if(Math.Abs(rx)>box*.5+.71||Math.Abs(ry)>box*.5+.71)continue;
                    if(clear){if(Math.Abs(rx)<=box*.5&&Math.Abs(ry)<=box*.5)for(int j=begin;j<end;j++)dst[map.Atlas[j]-offset]=new Color32(0,0,0,0);continue;}
                    float sa=0,sr=0,sg=0,sb=0;
                    SampleTransform(src,sw,sh,rx,ry,co,si,sx,sy,op,flipX,flipY,box*.5,samples,ref sa,ref sr,ref sg,ref sb);
                    if(sa<.001f)continue;
                    for(int j=begin;j<end;j++){int i=map.Atlas[j]-offset;Color32 bg=dst[i];float ba=bg.a*(1-sa/255f),oa=sa+ba;dst[i]=new Color32(ToByte((sr+ba*bg.r)/oa),ToByte((sg+ba*bg.g)/oa),ToByte((sb+ba*bg.b)/oa),ToByte(oa));}
                }
            }
            Interlocked.Add(ref candidateCount,candidates);return dst;
        }

        // Sampling quality is independent of the server performance profile.
        // Bounded 1x1 to 4x4 sampling for minification, with transparent-edge
        // premultiplication. The same result is previewed and exported losslessly.
        private static int SampleCount(double sx,double sy)
        {return Math.Max(1,Math.Min(4,(int)Math.Ceiling(1.0/Math.Max(.0001,Math.Min(sx,sy)))));}
        private static void SampleTransform(Color32[] src,int sw,int sh,double rx,double ry,double co,double si,double sx,double sy,float opacity,bool flipX,bool flipY,double clip,int samples,ref float a,ref float r,ref float g,ref float b,double footprint=1.0)
        {
            float weight=opacity/(samples*samples);
            for(int iy=0;iy<samples;iy++)for(int ix=0;ix<samples;ix++)
            {
                double dx=((ix+.5)/samples-.5)*footprint,dy=((iy+.5)/samples-.5)*footprint;
                double x=rx+co*dx+si*dy,y=ry-si*dx+co*dy;
                if(Math.Abs(x)>clip||Math.Abs(y)>clip)continue;
                double u=(flipX?-x:x)/sx+sw*.5,v=(flipY?-y:y)/sy+sh*.5;
                SamplePremultiplied(src,sw,sh,u,v,weight,ref a,ref r,ref g,ref b);
            }
        }
        private static void SamplePremultiplied(Color32[] src,int w,int h,double u,double v,float op,ref float a,ref float r,ref float g,ref float b)
        {
            if(u<0||u>=w||v<0||v>=h)return;
            double fx=u-.5,fy=h-v-.5;int ix=(int)Math.Floor(fx),iy=(int)Math.Floor(fy);float tx=(float)(fx-ix),ty=(float)(fy-iy);
            for(int q=0;q<4;q++)
            {
                int x=q&1,y=q>>1;var c=src[ClampIndex(iy+y,h)*w+ClampIndex(ix+x,w)];
                float weight=(x==0?1-tx:tx)*(y==0?1-ty:ty)*c.a*op;
                a+=weight;r+=weight*c.r;g+=weight*c.g;b+=weight*c.b;
            }
        }
        private void DrawEditor(BasePlayer p,Editor e)
        {
            if(!EditorAllowed(p,e))return;
            if(e.InitialMapWait){DrawLoadingEditor(p,e);return;}
            if(e.PendingViewKey!=null){UpdateEditorStatus(p,e);return;}
            var target=EditTarget(e);
            if(e.Applied!=null&&!AppliedMatches(e,target))
            {
                e.Applied=null;if(e.Reediting){ResetDesign(e);e.Message="Tattoo changed externally. Applied-batch editing was discarded.";}
            }
            if((e.HasStage&&(target.tattooHeadCrc!=e.BaseHead||target.tattooBodyCrc!=e.BaseBody))||
               (e.PreviewSnapshot&&(target.tattooHeadCrc!=e.PreviewHead||target.tattooBodyCrc!=e.PreviewBody)))
            {Invalidate(e);ReleasePreview(e);e.Message="Tattoo changed externally. Preview again or discard the layer design.";}
            if(e.Visual!=null&&!e.Busy&&e.RenderJob==null)EnsureBodyPreview(p,e);
            int region=RegionIndex(e.Area);
            bool rebuild=!e.UiOpen||e.UiMap!=e.Visual||(e.Visual==null&&e.UiRegion!=region)
                ||e.UiZoom!=e.Zoom||e.UiZoomX!=e.ZoomX||e.UiZoomY!=e.ZoomY;
            if(rebuild)BuildEditorShell(p,e);
            if(!rebuild&&e.UiUrlDirty)RefreshUrlField(p,e);
            var batch=new CuiElementContainer();
            UpdateControlGroup(p,e,batch,"header",UiKey(e.Remote,e.Remote?SafeDisplay(target.displayName):"",e.Remote?target.IsConnected:false,e.ConfirmClose,!e.Remote&&LibraryAllowed(p)),c=>{
                Label(c,ThemeTitle(e.Remote?"ADMIN STUDIO":"CREATIVE STUDIO"),.025f,.94f,.70f,.045f,20);
                if(e.Remote)
                {
                    Label(c,"TARGET: "+SafeDisplay(target.displayName)+" / "+e.TargetId+(target.IsConnected?"":" [sleeping]"),.025f,.895f,.70f,.04f,13,TextAnchor.MiddleLeft,UiAccent);
                    Btn(c,e,"MODERATION","moderation",.74f,.94f,.13f,.04f);
                }
                if(!e.Remote)
                {
                    Label(c,"Import, place and preview tattoo designs",.025f,.895f,.70f,.035f,13,TextAnchor.MiddleLeft,UiMuted);
                    if(LibraryAllowed(p))Btn(c,e,"LIBRARY","library",.74f,.94f,.13f,.04f);
                }
                Btn(c,e,e.ConfirmClose?"CONFIRM CLOSE":"CLOSE","close",.875f,.94f,.10f,.04f);
            });
            UpdateControlGroup(p,e,batch,"source",UiKey(e.Busy&&jobs.ContainsKey(e.Owner),e.Source!=null,e.SourceName,e.Mode),c=>{
                Label(c,"01   IMAGE / IMPORT",.025f,.835f,.265f,.04f,15);
                Label(c,"TRANSFORM",.025f,.608f,.265f,.023f,13);
                Btn(c,e,e.Busy&&jobs.ContainsKey(e.Owner)?"CANCEL LOAD":"LOAD IMAGE",e.Busy&&jobs.ContainsKey(e.Owner)?"canceljob":"load",.025f,.73f,.265f,.043f);
                Label(c,e.Source==null?"Paste URL, press Enter, then Load":e.SourceName+" | source ready",.025f,.685f,.265f,.04f,12);
                Btn(c,e,"FIT","mode fit",.025f,.642f,.083f,.04f,e.Mode=="fit");
                Btn(c,e,"STRETCH","mode stretch",.115f,.642f,.085f,.04f,e.Mode=="stretch");
                Btn(c,e,"CROP","mode crop",.207f,.642f,.083f,.04f,e.Mode=="crop");
            });
            UpdateControlGroup(p,e,batch,"scale",UiKey(e.Scale),c=>{
                NumericControl(c,e,"Scale (%)",e.Scale,"scale",.025f,.58f,1,500);
            });
            UpdateControlGroup(p,e,batch,"rotation",UiKey(e.Rotation),c=>{
                NumericControl(c,e,"Rotation (deg)",e.Rotation,"rotation",.025f,.510f,0,359);
            });
            UpdateControlGroup(p,e,batch,"opacity",UiKey(e.Opacity),c=>{
                NumericControl(c,e,"Opacity (%)",e.Opacity,"opacity",.025f,.440f,0,100);
            });
            UpdateControlGroup(p,e,batch,"x",UiKey(e.X,e.Visual!=null,e.VX,e.VY,e.Area.Width,e.Area.Height),c=>{
                NumericControl(c,e,"Position X",e.X,"x",.025f,.370f,e.Visual!=null&&e.VX>=0?-e.VX:-e.Area.Width,e.Visual!=null&&e.VX>=0?VW-1-e.VX:e.Area.Width);
            });
            UpdateControlGroup(p,e,batch,"y",UiKey(e.Y,e.Visual!=null,e.VX,e.VY,e.Area.Width,e.Area.Height),c=>{
                NumericControl(c,e,"Position Y",e.Y,"y",.025f,.300f,e.Visual!=null&&e.VY>=0?-e.VY:-e.Area.Height,e.Visual!=null&&e.VY>=0?VH-1-e.VY:e.Area.Height);
            });
            UpdateControlGroup(p,e,batch,"flip",UiKey(e.FlipX,e.FlipY),c=>{
                Btn(c,e,"FLIP H","flip x",.025f,.205f,.083f,.04f,e.FlipX);
                Btn(c,e,"FLIP V","flip y",.115f,.205f,.085f,.04f,e.FlipY);
                Btn(c,e,"RESET","reset",.207f,.205f,.083f,.04f);
                Btn(c,e,"DUPLICATE LAYER","layerduplicate",.025f,.153f,.265f,.04f);
            });
            var names=new List<string>();
            if(e.Visual==null)
            {
                if(settings.Regions!=null)foreach(var pair in settings.Regions)if(SafeName(pair.Key)&&ValidRegion(pair.Value)&&pair.Value.Side==e.Side)names.Add(pair.Key);
                names.Sort(StringComparer.Ordinal);e.Page=Math.Max(0,Math.Min(e.Page,(Math.Max(1,names.Count)-1)/3));
            }
            UpdateControlGroup(p,e,batch,"view",UiKey(e.Visual!=null,e.Gender,e.Side,e.Visual==null?e.Name:"",e.Zoom,e.ZoomY,e.CensorInverted,e.Page,UiKey(names.ToArray())),c=>{
                e.SliderNames.Remove("orbit");e.SliderNames.Remove("zoom");e.SliderNames.Remove("pan");e.SliderNames.Remove("pitch");
                Label(c,e.Visual!=null?(IsOrbitView(e.Side)?"02   360 / BODY PLACEMENT":"02   BODY PLACEMENT"):"02   UV PLACEMENT",.32f,.835f,.36f,.04f,15,TextAnchor.MiddleCenter);
                if(e.Visual!=null)
                {
                    Btn(c,e,"MALE","gender male",.32f,.79f,.085f,.04f,e.Gender=="male");
                    Btn(c,e,"FEMALE","gender female",.41f,.79f,.085f,.04f,e.Gender=="female");
                    EditorOrbitSlider(c,e);
                    Btn(c,e,"UV MODE","uv",.50f,.79f,IsBareOrbit(e.Side) ? .173f : .083f,.04f);
                    if(!IsBareOrbit(e.Side))Btn(c,e,"360 VIEW","view "+OrbitKey(ViewAngle(e.Side),ViewPitch(e.Side)),.59f,.79f,.083f,.04f);
                    Btn(c,e,"RESET VIEW","camerareset",.32f,.743f,.15f,.035f);
                    if(settings.EnablePreviewCensorship)Btn(c,e,ShowCensor(e.CensorInverted)?"CENSOR ON":"CENSOR OFF","censor",.515f,.743f,.16f,.035f,ShowCensor(e.CensorInverted));
                    Label(c,"ZOOM",.315f,.697f,.05f,.026f,10,TextAnchor.MiddleCenter);
                    Label(c,e.Zoom+"%",.315f,.255f,.05f,.025f,10,TextAnchor.MiddleCenter);
                    VerticalSliderTrack(c,"TSA.Controls.Content",EditorSliderName(e,"zoom"),.33f,.29f,.018f,.40f,Math.Max(0,Array.IndexOf(SliderZooms,e.Zoom))/3f);
                    Label(c,"PAN",.608f,.697f,.04f,.026f,10,TextAnchor.MiddleCenter);
                    VerticalSliderTrack(c,"TSA.Controls.Content",EditorSliderName(e,"pan"),.62f,.29f,.017f,.40f,PanFraction(CropTop(e),CropHeight(e)));
                    if(IsOrbitView(e.Side))
                    {
                        Label(c,"PITCH",.649f,.697f,.04f,.026f,10,TextAnchor.MiddleCenter);
                        Label(c,ViewPitch(e.Side)+"°",.649f,.255f,.04f,.025f,10,TextAnchor.MiddleCenter);
                        VerticalSliderTrack(c,"TSA.Controls.Content",EditorSliderName(e,"pitch"),.66f,.29f,.017f,.40f,(ViewPitch(e.Side)+90)/180f);
                    }
                }
                else
                {
                    Btn(c,e,"HEAD","region head",.32f,.79f,.083f,.04f,e.Name=="head");
                    Btn(c,e,"BODY","region body",.41f,.79f,.083f,.04f,e.Name=="body");
                    Btn(c,e,"VISUAL MODE","visual",.50f,.79f,.173f,.04f);
                    Btn(c,e,"FRONT","side front",.32f,.745f,.083f,.04f,e.Side=="front");
                    Btn(c,e,"BACK","side back",.41f,.745f,.083f,.04f,e.Side=="back");
                    for(int i=0;i<3&&e.Page*3+i<names.Count;i++)Btn(c,e,names[e.Page*3+i],"region "+names[e.Page*3+i],.32f+i*.12f,.125f,.115f,.037f,e.Name==names[e.Page*3+i]);
                    if(names.Count>3){Btn(c,e,"<","page -1",.50f,.745f,.08f,.04f);Btn(c,e,">","page 1",.59f,.745f,.083f,.04f);}
                }
            });
            UpdateControlGroup(p,e,batch,"position",UiKey(e.Visual!=null,e.VX,e.VY,e.X,e.Y,e.Area.Texture,e.Name),c=>{
                if(e.Visual!=null)
                    Label(c,e.VX<0?"Click or drag to place a tattoo":e.Area.Texture.ToUpperInvariant()+" | "+(e.VX+e.X)+", "+(e.VY+e.Y),.32f,.17f,.36f,.03f,12,TextAnchor.MiddleCenter);
                else
                    Label(c,"UV atlas | "+e.Name,.32f,.17f,.36f,.035f,12,TextAnchor.MiddleCenter);
            });
            var layerKeys=new List<string>();foreach(var entry in e.Layers){layerKeys.Add(entry.Name);layerKeys.Add(entry.View);}
            bool showNative=settings.EnableNative3D&&(e.Remote?CanModerate(p):NativePermission(p));
            UpdateControlGroup(p,e,batch,"layers",UiKey(e.Source!=null,ActivePlaced(e),e.Remote,e.ConfirmDeleteDraft,showNative,e.Reediting,e.Applied!=null,settings.EnableAppliedLayerEditing,UiKey(layerKeys.ToArray())),c=>{
                Label(c,"03   DESIGN LAYERS",.705f,.835f,.27f,.04f,15);
                Label(c,e.Reediting?"Editing last applied batch":"Existing tattoos are the protected base",.705f,.785f,.27f,.035f,12);
                Btn(c,e,"KEEP LAYER","layerkeep",.705f,.73f,.16f,.043f,ActivePlaced(e));
                Btn(c,e,"DISCARD ACTIVE","discardactive",.87f,.73f,.105f,.043f);
                Label(c,e.Source==null?"No active image":ActivePlaced(e)?"Active placement (editable)":"Active image (not placed)",.705f,.68f,.27f,.035f,12);
                for(int i=0;i<e.Layers.Count;i++)
                {
                    var layer=e.Layers[i];float y=.625f-i*.055f;
                    Btn(c,e,(i+1)+". "+layer.Name+" / "+layer.View,"layeredit "+i,.705f,y,.216f,.045f);
                    Btn(c,e,"X","layerdel "+i,.926f,y,.049f,.045f);
                }
                Label(c,e.Reediting?"Apply replaces the previous batch.":"Head and body are applied separately.",.705f,.307f,.27f,.032f,12);
                if(!e.Remote&&settings.EnableAppliedLayerEditing&&e.Applied!=null&&!e.Reediting)
                    Btn(c,e,"EDIT LAST APPLIED","reedit",.705f,.263f,.27f,.038f);
                else Label(c,e.Reediting?"Remove layers or select one to edit.":"Click a tattoo or select a layer.",.705f,.263f,.27f,.038f,12);
                if(!e.Remote)
                {
                    Btn(c,e,"SAVE DRAFT","draft save",.705f,.205f,.102f,.043f);
                    Btn(c,e,"RESUME","draft load",.812f,.205f,.078f,.043f);
                    Btn(c,e,e.ConfirmDeleteDraft?"CONFIRM":"DEL DRAFT","draft delete",.895f,.205f,.080f,.043f);
                }
                if(showNative)Btn(c,e,"NATIVE 3D","native",.705f,.15f,.112f,.042f);
            });
            UpdateControlGroup(p,e,batch,"actions",UiKey(e.HasUndo,e.Redo.Count>0,e.ApplyQueued,e.Busy,e.HasStage,showNative),c=>{
                Btn(c,e,"CLEAR AREA","clear",.025f,.105f,.265f,.05f);
                Btn(c,e,"DISCARD DESIGN","discard",.025f,.045f,.265f,.045f);
                Btn(c,e,"UNDO","undo",showNative ? .822f:.705f,.15f,showNative ? .074f:.13f,.042f,e.HasUndo);
                Btn(c,e,"REDO","redo",showNative ? .901f:.845f,.15f,showNative ? .074f:.13f,.042f,e.Redo.Count>0);
                Btn(c,e,"PREVIEW","preview",.705f,.105f,.27f,.04f);
                Btn(c,e,e.ApplyQueued?"APPLY QUEUED":e.Busy?"WORKING":e.HasStage?"APPLY TATTOO":"APPLY (PREVIEW FIRST)","apply",.70f,.045f,.275f,.05f,e.HasStage&&!e.Busy);
            });
            if(batch.Count>0)SendUi(p,batch);
            UpdatePreviewUi(p,e);UpdateEditorStatus(p,e);
        }
        private static string UiKey(params object[] values)
        {
            var b=new System.Text.StringBuilder();
            foreach(object v in values){string t=Convert.ToString(v,CultureInfo.InvariantCulture)??"";b.Append(t.Length).Append(':').Append(t);}
            return b.ToString();
        }
        private void UpdateControlGroup(BasePlayer p,Editor e,CuiElementContainer batch,string key,string signature,Action<CuiElementContainer> build)
        {
            string before;
            bool existed=e.UiControlKeys.TryGetValue(key,out before);
            if(existed&&before==signature){uiControlSkipped++;return;}
            string name="TSA.Controls."+key;
            var c=new CuiElementContainer();build(c);
            if(existed)CuiHelper.DestroyUi(p,name);Group(batch,"TSA.Controls",name);
            foreach(var element in c)
            {
                if(element.Parent=="TSA.Controls.Content")element.Parent=name;
                batch.Add(element);
            }
            e.UiControlKeys[key]=signature;uiControlUpdated++;
        }
        private void UpdateEditorStatus(BasePlayer p,Editor e)
        {
            if(p==null||e.Closed||!e.UiOpen||!p.IsConnected)return;
            string status=e.PendingViewKey!=null?"Loading character view...":e.ConfirmClose?"Unsaved design. Press Confirm Close again, or keep editing.":
                e.ApplyQueued?"Apply queued; waiting for a free worker.":e.RenderJob!=null&&!e.Busy?"Rendering latest placement...":e.Message;
            if(e.PickerPending)status+=" | Loading placement controls...";
            if(e.UiStatus==status){uiStatusSkipped++;return;}
            if(e.UiStatus!=null)CuiHelper.DestroyUi(p,"TSA.Status");var c=new CuiElementContainer();
            c.Add(new CuiLabel{Text={Text=status,FontSize=12,Align=TextAnchor.MiddleLeft,Color=UiMuted},
                RectTransform={AnchorMin="0.32 0.035",AnchorMax="0.677 0.103"}},EditorRoot,"TSA.Status");
            SendUi(p,c);e.UiStatus=status;
        }
        private static void Group(CuiElementContainer c,string parent,string name)
        {c.Add(new CuiElement{Parent=parent,Name=name,Components={new CuiRectTransformComponent{AnchorMin="0 0",AnchorMax="1 1"}}});}
        private string SerializeUi(CuiElementContainer c)
        {
            long started=Stopwatch.GetTimestamp();
            try{return CuiHelper.ToJson(c,false);}
            finally{long elapsed=Stopwatch.GetTimestamp()-started;uiJsonTicks+=elapsed;uiJsonMax=Math.Max(uiJsonMax,elapsed);}
        }
        private void PublishUi(BasePlayer p,string json)
        {
            long started=Stopwatch.GetTimestamp();
            try{uiBytes+=System.Text.Encoding.UTF8.GetByteCount(json);uiMessages++;CuiHelper.AddUi(p,json);}
            finally{long elapsed=Stopwatch.GetTimestamp()-started;uiPublishTicks+=elapsed;uiPublishMax=Math.Max(uiPublishMax,elapsed);}
        }
        private void SendUi(BasePlayer p,CuiElementContainer c)
        {
            long started=Stopwatch.GetTimestamp();
            try{PublishUi(p,SerializeUi(c));}
            finally{long elapsed=Stopwatch.GetTimestamp()-started;uiMainTicks+=elapsed;uiMainMax=Math.Max(uiMainMax,elapsed);}
        }
        private void AddUrlField(CuiElementContainer c,Editor e)
        {
            ThemeInput(c,EditorRoot,"TSA.URL",.025f,.785f,.265f,.043f);
            c.Add(new CuiElement {Parent="TSA.URL",Name="TSA.Input",Components={new CuiInputFieldComponent{Text=e.Url,Command=Cmd(e,"url"),CharsLimit=2048,FontSize=13,Align=TextAnchor.MiddleLeft,Color=UiText,NeedsKeyboard=true},new CuiRectTransformComponent{AnchorMin="0.02 0",AnchorMax="0.98 1"}}});
        }
        private void RefreshUrlField(BasePlayer p,Editor e)
        {
            CuiHelper.DestroyUi(p,"TSA.URL");var c=new CuiElementContainer();AddUrlField(c,e);SendUi(p,c);e.UiUrlDirty=false;
        }
        private void BuildEditorShell(BasePlayer p,Editor e)
        {
            CancelPickerUi(e);e.UiControlKeys.Clear();e.SliderNames.Clear();e.UiStatus=null;
            CuiHelper.DestroyUi(p,EditorRoot);var c=new CuiElementContainer();
            c.Add(new CuiPanel { Image={Color=UiBackground},RectTransform={AnchorMin="0.035 0.035",AnchorMax="0.965 0.965"},CursorEnabled=true,KeyboardEnabled=true },"Overlay",EditorRoot);
            ThemeBackdrop(c,EditorRoot,.035f,.035f,.965f,.965f);
            ThemeHeader(c,EditorRoot,.889f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Import",.014f,.637f,.301f,.884f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Transform",.014f,.193f,.301f,.633f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.LeftActions",.014f,.035f,.301f,.184f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Body",.310f,.115f,.687f,.884f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Layers",.694f,.258f,.986f,.884f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Actions",.694f,.035f,.986f,.253f);
            ThemeCard(c,EditorRoot,EditorRoot+".Theme.Status",.310f,.035f,.687f,.104f);
            ThemePanel(c,EditorRoot,EditorRoot+".Theme.StatusAccent",.310f,.035f,.313f,.104f,UiAccent);
            Group(c,EditorRoot,"TSA.Controls");
            c.Add(new CuiLabel { Text={Text="Made by Snus",FontSize=12,Align=TextAnchor.MiddleRight,Color=UiMuted},RectTransform={AnchorMin="0.76 0.005",AnchorMax="0.975 0.035"} },EditorRoot,"TSA.Credit");
            AddUrlField(c,e);e.UiUrlDirty=false;
            // Visual mode renders staged UV data back onto a precomputed mesh view; UV mode shows the atlas.
            int halfWidth=e.Visual!=null?110:RegionIndex(e.Area)==0?112:152;int halfHeight=e.Visual!=null?176:RegionIndex(e.Area)==0?112:76;
            c.Add(new CuiPanel{Image={Color=UiBorder},RectTransform={AnchorMin="0.497 0.47",AnchorMax="0.497 0.47",OffsetMin=(-halfWidth-2).ToString(CultureInfo.InvariantCulture)+" "+(-halfHeight-2).ToString(CultureInfo.InvariantCulture),OffsetMax=(halfWidth+2).ToString(CultureInfo.InvariantCulture)+" "+(halfHeight+2).ToString(CultureInfo.InvariantCulture)}},EditorRoot,"TSA.Preview.Frame");
            c.Add(new CuiPanel{Image={Color=UiCard},RectTransform={AnchorMin="0.497 0.47",AnchorMax="0.497 0.47",OffsetMin=(-halfWidth).ToString(CultureInfo.InvariantCulture)+" "+(-halfHeight).ToString(CultureInfo.InvariantCulture),OffsetMax=halfWidth.ToString(CultureInfo.InvariantCulture)+" "+halfHeight.ToString(CultureInfo.InvariantCulture)}},EditorRoot,"TSA.Preview");
            Group(c,"TSA.Preview","TSA.ImageLayer");Group(c,"TSA.Preview","TSA.OutlineLayer");Group(c,"TSA.Preview","TSA.Picker");
            SendUi(p,c);e.UiOpen=true;e.UiMap=e.Visual;e.UiRegion=RegionIndex(e.Area);e.UiCrc=uint.MaxValue;e.UiOutline=null;e.DragName=null;e.UiZoom=e.Zoom;e.UiZoomX=e.ZoomX;e.UiZoomY=e.ZoomY;
            QueuePickerUi(e);
        }
        private static void PreviewMaskRect(CuiElementContainer c,string parent,int x0,int y0,int x1,int y1,int left,int top,int width,int height)
        {
            float l=Math.Max(0f,(x0-left)/(float)width),r=Math.Min(1f,(x1-left)/(float)width);
            float b=Math.Max(0f,1f-(y1-top)/(float)height),t=Math.Min(1f,1f-(y0-top)/(float)height);
            if(r<=l||t<=b)return;
            c.Add(new CuiPanel{Image={Color="0.43 0.43 0.43 1"},RectTransform={AnchorMin=A(l,b),AnchorMax=A(r,t)}},parent);
        }
        // Project a conservative anatomical privacy region using the same orthographic
        // camera as the new orbit bake. This is a display-only overlay.
        private static void OrbitPrivacyBox(CuiElementContainer c,string parent,int angle,int pitch,double xmin,double xmax,double ymin,double ymax,double zmin,double zmax,int left,int top,int width,int height)
        {
            double a=angle*Math.PI/180,b=pitch*Math.PI/180,ca=Math.Cos(a),sa=Math.Sin(a),cb=Math.Cos(b),sb=Math.Sin(b);
            double mid=1.82-VH/(2*267.0),minX=double.MaxValue,minY=double.MaxValue,maxX=double.MinValue,maxY=double.MinValue;
            for(int i=0;i<8;i++)
            {
                double x=(i&1)==0?xmin:xmax,y=((i&2)==0?ymin:ymax)-mid,z=((i&4)==0?zmin:zmax)-.06;
                double sx=VW/2.0+(x*ca-z*sa)*267.0,sy=VH/2.0-(-x*sa*sb+y*cb-z*ca*sb)*267.0;
                minX=Math.Min(minX,sx);maxX=Math.Max(maxX,sx);minY=Math.Min(minY,sy);maxY=Math.Max(maxY,sy);
            }
            PreviewMaskRect(c,parent,(int)Math.Floor(minX)-3,(int)Math.Floor(minY)-3,(int)Math.Ceiling(maxX)+3,(int)Math.Ceiling(maxY)+3,left,top,width,height);
        }
        private static void AddMannequinCensor(CuiElementContainer c,string parent,string gender,string view,int left,int top,int width,int height)
        {
            // Coordinates are calibrated to the bundled 320x512 mannequin images.
            // Pure UI overlays: never enter the tattoo texture, lighting or projection data.
            int angle=ViewAngle(view);bool orbit=IsOrbitView(view);bool female=gender=="female";
            int pitch=ViewPitch(view);
            if(IsBareOrbit(view))
            {
                // Independently projected privacy regions, not a full-width chest strip.
                // Retain extra coverage at steep viewing angles where depth matters.
                bool frontOrSide=angle<=90||angle>=270;
                bool elevated=pitch!=0;
                if(frontOrSide||elevated)
                {
                    if(elevated)
                    {
                        if(female) OrbitPrivacyBox(c,parent,angle,pitch,-.075,.075,.765,.93,-.022,.135,left,top,width,height);
                        else OrbitPrivacyBox(c,parent,angle,pitch,-.068,.068,.765,.92,-.02,.13,left,top,width,height);
                    }
                    else
                    {
                        if(female) OrbitPrivacyBox(c,parent,angle,pitch,-.060,.060,.78,.91,-.022,.135,left,top,width,height);
                        else OrbitPrivacyBox(c,parent,angle,pitch,-.055,.055,.78,.90,-.02,.13,left,top,width,height);
                    }
                }
                if(female&&(frontOrSide||elevated))
                {
                    // Separate coverage for each side; do not obscure the central chest.
                    // Keep the original depth extent and conservative pitch padding.
                    double low=elevated?1.215:1.230,high=elevated?1.355:1.345;
                    OrbitPrivacyBox(c,parent,angle,pitch,-.112,-.028,low,high,.03,.16,left,top,width,height);
                    OrbitPrivacyBox(c,parent,angle,pitch,.028,.112,low,high,.03,.16,left,top,width,height);
                }
                return;
            }
            if(pitch!=0)
            {
                if(angle>90&&angle<270&&Math.Abs(pitch)!=90)return;
                double a=angle*Math.PI/180,b=pitch*Math.PI/180;
                double gy=1.82-(female?275:265)/267.0,mid=1.82-VH/(2*267.0);
                double cx=VW/2.0-.075*Math.Sin(a)*267;
                double cy=VH/2.0-((gy-mid)*Math.Cos(b)-.075*Math.Cos(a)*Math.Sin(b))*267;
                int hw=(int)Math.Ceiling(267*(.075*Math.Abs(Math.Cos(a))+.025*Math.Abs(Math.Sin(a))));
                int hh=(int)Math.Ceiling(267*(.075*Math.Abs(Math.Sin(a)*Math.Sin(b))+.055*Math.Abs(Math.Cos(b))+.025*Math.Abs(Math.Cos(a)*Math.Sin(b))));
                PreviewMaskRect(c,parent,(int)Math.Floor(cx-hw),(int)Math.Floor(cy-hh),(int)Math.Ceiling(cx+hw),(int)Math.Ceiling(cy+hh),left,top,width,height);return;
            }
            if(angle==0||angle==30||angle==60||angle==90||angle==270||angle==300||angle==330)
            {
                int cx=160,cy=orbit?(female?275:265):(female?280:256);
                if(orbit){switch(angle){case 30:cx=151;cy=266;break;case 60:cx=149;cy=266;break;case 90:cx=165;cy=260;break;case 270:cx=163;cy=260;break;case 300:cx=169;cy=263;break;case 330:cx=166;cy=266;break;}if(female)cy+=9;}
                else {if(angle==90)cx=175;else if(angle==270)cx=145;}
                int half=angle==90||angle==270?13:23;
                PreviewMaskRect(c,parent,cx-half,cy-17,cx+half,cy+17,left,top,width,height);
            }
            if(female&&!orbit&&(angle==0||angle==90||angle==270))
            {
                // Legacy female mannequin has no top; cover only the breast area.
                int cx=angle==90?182:angle==270?137:160;
                int half=angle==0?39:18;
                PreviewMaskRect(c,parent,cx-half,131,cx+half,159,left,top,width,height);
            }
        }
        private void UpdatePreviewUi(BasePlayer p,Editor e)
        {
            if(e.UiCrc!=e.PreviewCrc)
            {
                CuiHelper.DestroyUi(p,"TSA.Image.Content");var c=new CuiElementContainer();Group(c,"TSA.ImageLayer","TSA.Image.Content");
                if(e.PreviewCrc!=0)c.Add(new CuiElement{Parent="TSA.Image.Content",Name="TSA.Preview.Image",Components={new CuiRawImageComponent{Png=e.PreviewCrc.ToString(CultureInfo.InvariantCulture),Color="1 1 1 1"},new CuiRectTransformComponent{AnchorMin="0 0",AnchorMax="1 1"}}});
                else c.Add(new CuiLabel{Text={Text=e.BasePreview!=null||e.BasePreviewWanted?"Loading body preview...":"Preview not rendered",FontSize=13,Align=TextAnchor.MiddleCenter,Color=UiMuted},RectTransform={AnchorMin="0 0",AnchorMax="1 1"}},"TSA.Image.Content");
                if(e.PreviewCrc!=0&&e.Visual!=null&&ShowCensor(e.CensorInverted))AddMannequinCensor(c,"TSA.Image.Content",e.Gender,e.Side,CropLeft(e),CropTop(e),CropWidth(e),CropHeight(e));
                SendUi(p,c);e.UiCrc=e.PreviewCrc;
            }
            string outline=e.Visual!=null?e.VX+":"+e.VY+":"+e.X+":"+e.Y+":"+e.Scale+":"+e.Rotation+":"+e.SW+":"+e.SH+":"+e.Mode:e.Area.X+":"+e.Area.Y+":"+e.Area.Width+":"+e.Area.Height;
            if(outline==e.UiOutline)return;
            CuiHelper.DestroyUi(p,"TSA.Outline.Content");var o=new CuiElementContainer();Group(o,"TSA.OutlineLayer","TSA.Outline.Content");
            int aw=WidthFor(RegionIndex(e.Area)),ah=HeightFor(RegionIndex(e.Area));
            if(e.Visual!=null&&e.VX>=0){float cw=CropWidth(e),ch=CropHeight(e),cx=(e.VX+e.X-CropLeft(e))/cw,cy=1f-(e.VY+e.Y-CropTop(e))/ch;double a=e.Rotation*Math.PI/180;double hw=36*e.Scale/100.0,hh=hw;if(e.Source!=null&&e.SW>0&&e.SH>0&&e.Mode=="fit"){if(e.SW>e.SH)hh*=e.SH/(double)e.SW;else hw*=e.SW/(double)e.SH;}float halfX=(float)(hw*Math.Abs(Math.Cos(a))+hh*Math.Abs(Math.Sin(a))),halfY=(float)(hw*Math.Abs(Math.Sin(a))+hh*Math.Abs(Math.Cos(a)));float l=Math.Max(0,cx-halfX/cw),b=Math.Max(0,cy-halfY/ch),r=Math.Min(1,cx+halfX/cw),t=Math.Min(1,cy+halfY/ch);if(r>l&&t>b)Outline(o,l,b,r,t);}
            else if(e.Visual==null&&(e.Area.Width<aw||e.Area.Height<ah))Outline(o,(float)e.Area.X/aw,1f-(float)(e.Area.Y+e.Area.Height)/ah,(float)(e.Area.X+e.Area.Width)/aw,1f-(float)e.Area.Y/ah);
            SendUi(p,o);e.UiOutline=outline;
            UpdateDragMarker(p,e);
        }
        private void UpdateDragMarker(BasePlayer p,Editor e)
        {
            if(e.DragName!=null){CuiHelper.DestroyUi(p,e.DragName);e.DragName=null;}
            if(!settings.EnableDragPlacement||e.Visual==null||e.VX<0)return;
            float cx=(e.VX+e.X+.5f-CropLeft(e))/CropWidth(e),cy=1f-(e.VY+e.Y+.5f-CropTop(e))/CropHeight(e);if(cx<0||cx>1||cy<0||cy>1)return;
            e.DragName="TSA.Drag."+e.Token+"."+(++e.DragRevision);
            var c=new CuiElementContainer();
            c.Add(new CuiElement{Parent="TSA.Preview",Name=e.DragName,Components={
                new CuiImageComponent{Color=UiMarker},
                new CuiRectTransformComponent{AnchorMin=A(cx,cy),AnchorMax=A(cx,cy),OffsetMin="-9 -9",OffsetMax="9 9"},
                new CuiDraggableComponent{LimitToParent=true,ParentLimitIndex=1,DropAnywhere=true,AllowSwapping=false,DragAlpha=0.75f,PositionRPC=CommunityEntity.DraggablePositionSendType.NormalizedParent}
            }});SendUi(p,c);
        }
        private void OnCuiDraggableDrag(BasePlayer p,string name,Vector3 position,CommunityEntity.DraggablePositionSendType type)
        {
            if(HandleSliderDrag(p,name,position,type))return;
            Editor e;
            if(!settings.EnableDragPlacement||p==null||!editors.TryGetValue(p.userID,out e)||!EditorAllowed(p,e)||e.DragName==null||name!=e.DragName||e.Visual==null)return;
            if(e.Busy||jobs.ContainsKey(p.userID)||!EditorReady(p,e)){e.UiOutline=null;return;}
            if(type!=CommunityEntity.DraggablePositionSendType.NormalizedParent||float.IsNaN(position.x)||float.IsNaN(position.y)||float.IsInfinity(position.x)||float.IsInfinity(position.y)||position.x<0||position.x>1||position.y<0||position.y>1){e.UiOutline=null;DrawEditor(p,e);return;}
            int x=CropLeft(e)+Math.Min(CropWidth(e)-1,(int)(position.x*CropWidth(e))),y=CropTop(e)+Math.Min(CropHeight(e)-1,(int)((1-position.y)*CropHeight(e))),pick=e.Visual.Pick[y*VW+x];
            if(pick<0){e.UiOutline=null;e.Message="Drop the marker on the body.";DrawEditor(p,e);return;}
            int n=pick<VHead?0:1;if(!CanPickRegion(e,n)){e.UiOutline=null;DrawEditor(p,e);return;}e.Last=Time.realtimeSinceStartup;e.VX=x;e.VY=y;e.X=e.Y=0;
            e.Area=new Region{Texture=n==0?"head":"body",Width=WidthFor(n),Height=HeightFor(n)};e.Name=e.Area.Texture;
            Invalidate(e);e.UiOutline=null;e.Message="Placement moved. Preview updating.";DrawEditor(p,e);ScheduleVisualPreview(p,e);
        }
        private void Outline(CuiElementContainer c,float l,float b,float r,float t)
        {
            const string color=UiOutline;
            foreach(var edge in new[]{new[]{l,b,r,Math.Min(t,b+.006f)},new[]{l,Math.Max(b,t-.006f),r,t},new[]{l,b,Math.Min(r,l+.004f),t},new[]{Math.Max(l,r-.004f),b,r,t}})
                c.Add(new CuiPanel{Image={Color=color},RectTransform={AnchorMin=A(edge[0],edge[1]),AnchorMax=A(edge[2],edge[3])}},"TSA.Outline.Content");
        }
        // Native Rust CUI draggable handle. The handle is confined to a narrow
        // track, and the client reports its normalized centre on mouse release.
        // No preview work or network messages are generated for intermediate motion.
        private const float SliderHalfThumb=.035f;
        private static string EditorSliderName(Editor e,string key)
        {
            string name="TSA.Slider.Editor."+e.Token+"."+key+"."+Guid.NewGuid().ToString("N");
            e.SliderNames[key]=name;
            return name;
        }
        private void SliderTrack(CuiElementContainer c,string parent,string name,float x,float y,float w,float h,float fraction)
        {
            fraction=Math.Max(0f,Math.Min(1f,fraction));
            float inset=SliderHalfThumb, thumb=inset+(1f-2f*inset)*fraction;
            string track=name+".Track";
            c.Add(new CuiElement{Parent=parent,Name=track,Components={new CuiRectTransformComponent{AnchorMin=A(x,y),AnchorMax=A(x+w,y+h)}}});
            c.Add(new CuiPanel{Image={Color=UiRail},RectTransform={AnchorMin=A(inset,.40f),AnchorMax=A(1f-inset,.60f)}},track);
            if(fraction>0)c.Add(new CuiPanel{Image={Color=UiAccent},RectTransform={AnchorMin=A(inset,.40f),AnchorMax=A(thumb,.60f)}},track);
            // Full track height prevents vertical movement; relative width keeps endpoints
            // consistent across resolutions. DropAnywhere=false restores the old visual
            // position if the server rejects the event; accepted values rebuild the group.
            c.Add(new CuiElement{Parent=track,Name=name,Components={
                new CuiImageComponent{Color=UiThumb},
                new CuiRectTransformComponent{AnchorMin=A(thumb-inset,0f),AnchorMax=A(thumb+inset,1f)},
                new CuiDraggableComponent{LimitToParent=true,ParentLimitIndex=1,DropAnywhere=false,AllowSwapping=false,DragAlpha=0.9f,PositionRPC=CommunityEntity.DraggablePositionSendType.NormalizedParent}
            }});
        }
        private void VerticalSliderTrack(CuiElementContainer c,string parent,string name,float x,float y,float w,float h,float fraction)
        {
            fraction=Math.Max(0f,Math.Min(1f,fraction));float inset=SliderHalfThumb,thumb=inset+(1f-2f*inset)*fraction;
            string track=name+".Track";
            c.Add(new CuiElement{Parent=parent,Name=track,Components={new CuiRectTransformComponent{AnchorMin=A(x,y),AnchorMax=A(x+w,y+h)}}});
            c.Add(new CuiPanel{Image={Color=UiRail},RectTransform={AnchorMin=A(.32f,inset),AnchorMax=A(.68f,1f-inset)}},track);
            if(fraction>0)c.Add(new CuiPanel{Image={Color=UiAccent},RectTransform={AnchorMin=A(.32f,inset),AnchorMax=A(.68f,thumb)}},track);
            c.Add(new CuiElement{Parent=track,Name=name,Components={new CuiImageComponent{Color=UiThumb},new CuiRectTransformComponent{AnchorMin=A(0,thumb-inset),AnchorMax=A(1,thumb+inset)},new CuiDraggableComponent{LimitToParent=true,ParentLimitIndex=1,DropAnywhere=false,AllowSwapping=false,DragAlpha=.9f,PositionRPC=CommunityEntity.DraggablePositionSendType.NormalizedParent}}});
        }
        private static float SliderFraction(float x)
        {return Math.Max(0f,Math.Min(1f,(x-SliderHalfThumb)/(1f-2f*SliderHalfThumb)));}
        private static int SliderNumber(float fraction,int min,int max)
        {return min+(int)Math.Round((max-min)*(double)fraction,MidpointRounding.AwayFromZero);}
        private static int SliderChoice(float fraction,int[] values)
        {return values[SliderNumber(fraction,0,values.Length-1)];}
        private bool HandleSliderDrag(BasePlayer p,string name,Vector3 position,CommunityEntity.DraggablePositionSendType type)
        {
            if(string.IsNullOrEmpty(name)||!name.StartsWith("TSA.Slider.",StringComparison.Ordinal))return false;
            if(stopping||p==null||!p.IsConnected||type!=CommunityEntity.DraggablePositionSendType.NormalizedParent||
                float.IsNaN(position.x)||float.IsInfinity(position.x)||position.x<0f||position.x>1f||
                float.IsNaN(position.y)||float.IsInfinity(position.y)||position.y<0f||position.y>1f)return true;
            float fraction=SliderFraction(position.x);
            Editor e;
            if(name.StartsWith("TSA.Slider.Editor.",StringComparison.Ordinal))
            {
                if(!editors.TryGetValue(p.userID,out e)||!e.UiOpen||!EditorAllowed(p,e)||e.Busy||jobs.ContainsKey(p.userID)||!EditorReady(p,e))return true;
                string key=null;
                foreach(var pair in e.SliderNames)if(pair.Value==name){key=pair.Key;break;}
                if(key==null)return true;
                // Only accept the current rendered view, including its range and session.
                if((key=="orbit"||key=="zoom"||key=="pitch"||key=="pan")&&(e.Visual==null||e.PendingViewKey!=null))return true;
                e.Last=Time.realtimeSinceStartup;e.ConfirmClose=false;e.ConfirmDeleteDraft=false;
                if(key=="orbit")
                {
                    bool orbit=IsOrbitView(e.Side);
                    if(orbit&&(!settings.EnableExperimentalOrbit||Math.Abs(ViewPitch(e.Side))==90))return true;
                    string view=OrbitKey(SliderChoice(fraction,orbit?OrbitAngles:LegacyAngles),ViewPitch(e.Side));
                    if(view!=e.Side)QueueVisualChange(p,e,e.Gender,view,false);
                    return true;
                }
                if(key=="pitch")
                {
                    if(!settings.EnableExperimentalOrbit||!IsOrbitView(e.Side))return true;
                    string view=OrbitKey(ViewAngle(e.Side),SliderChoice(SliderFraction(position.y),PitchAngles));
                    if(view!=e.Side)QueueVisualChange(p,e,e.Gender,view,false);return true;
                }
                if(key=="pan")
                {
                    if(e.Zoom>100&&!e.StageIsClear){SetCameraPan(e,SliderNumber(1f-SliderFraction(position.y),0,100));DrawEditor(p,e);ScheduleVisualPreview(p,e);}return true;
                }
                if(key=="zoom")
                {
                    int zoom=SliderChoice(SliderFraction(position.y),SliderZooms);
                    if(zoom!=e.Zoom){SetZoom(e,zoom);DrawEditor(p,e);if(!e.StageIsClear)ScheduleVisualPreview(p,e);}
                    return true;
                }
                int min,max,old;
                switch(key)
                {
                    case "scale":min=1;max=500;old=e.Scale;break;
                    case "rotation":min=0;max=359;old=e.Rotation;break;
                    case "opacity":min=0;max=100;old=e.Opacity;break;
                    case "x":if(e.Visual!=null&&e.VX<0)return true;min=e.Visual!=null?-e.VX:-e.Area.Width;max=e.Visual!=null?VW-1-e.VX:e.Area.Width;old=e.X;break;
                    case "y":if(e.Visual!=null&&e.VY<0)return true;min=e.Visual!=null?-e.VY:-e.Area.Height;max=e.Visual!=null?VH-1-e.VY:e.Area.Height;old=e.Y;break;
                    default:return true;
                }
                int value=SliderNumber(fraction,min,max);
                if(value!=old&&TransformValue(e,key,value,false))
                {
                    Invalidate(e);e.Message="Placement changed. Accurate preview updating.";DrawEditor(p,e);ScheduleVisualPreview(p,e);
                }
                return true;
            }
            LibraryUi ui;
            if(!libraryUis.TryGetValue(p.userID,out ui)||ui.Preview==null||!LibraryPreviewAllowed(ui))return true;
            string prefix="TSA.Slider.Library."+ui.Token+".";
            if(!name.StartsWith(prefix,StringComparison.Ordinal)||Time.realtimeSinceStartup<ui.NextInput||ui.Preview.Failed||ui.Preview.Stale)return true;
            var v=ui.Preview;string control=name.Substring(prefix.Length);bool orbitView=IsOrbitView(v.Side);
            if(orbitView&&!settings.EnableExperimentalOrbit)return true;
            ui.Last=Time.realtimeSinceStartup;ui.NextInput=ui.Last+.25f;
            if(control=="yaw"&&Math.Abs(ViewPitch(v.Side))!=90)LibraryPreviewInput(ui,"previewside",orbitView?OrbitKey(SliderChoice(fraction,OrbitAngles),ViewPitch(v.Side)):AngleView(false,SliderChoice(fraction,LegacyAngles)));
            else if(control=="pitch"&&orbitView)LibraryPreviewInput(ui,"previewside",OrbitKey(ViewAngle(v.Side),SliderChoice(SliderFraction(position.y),PitchAngles)));
            else if(control=="zoom")LibraryPreviewInput(ui,"previewzoom",SliderChoice(SliderFraction(position.y),SliderZooms).ToString(CultureInfo.InvariantCulture));
            else if(control=="pan")LibraryPreviewInput(ui,"previewpan",SliderNumber(1f-SliderFraction(position.y),0,100).ToString(CultureInfo.InvariantCulture));
            return true;
        }
        private void NumericControl(CuiElementContainer c,Editor e,string label,int value,string key,float x,float y,int min,int max)
        {
            Label(c,label,x,y,.19f,.025f,12);
            ThemeInput(c,"TSA.Controls.Content","TSA.Value."+key,x+.193f,y-.001f,.072f,.028f);
            c.Add(new CuiElement{Parent="TSA.Value."+key,Components={new CuiInputFieldComponent{Text=value.ToString(CultureInfo.InvariantCulture),Command=Cmd(e,"value "+key),CharsLimit=7,FontSize=13,Align=TextAnchor.MiddleCenter,Color=UiText,NeedsKeyboard=true},new CuiRectTransformComponent{AnchorMin="0 0",AnchorMax="1 1"}}});
            SliderTrack(c,"TSA.Controls.Content",EditorSliderName(e,key),x,y-.033f,.265f,.030f,(value-min)/(float)Math.Max(1,max-min));
        }
        private static readonly int[] PitchAngles={-90,-45,0,45,90};
        private static readonly int[] OrbitAngles={0,30,60,90,120,150,180,210,240,270,300,330};
        private static readonly int[] LegacyAngles={0,90,180,270};
        private static readonly int[] SliderZooms={100,150,200,400};
        private static string AngleView(bool orbit,int angle)
        {return orbit?OrbitKey(angle):LegacyView(OrbitKey(angle));}
        private void EditorOrbitSlider(CuiElementContainer c,Editor e)
        {
            bool orbit=IsOrbitView(e.Side);int angle=ViewAngle(e.Side);var values=orbit?OrbitAngles:LegacyAngles;
            if(Math.Abs(ViewPitch(e.Side))==90){Label(c,"POLE VIEW / ADJUST PITCH",.36f,.125f,.28f,.04f,12,TextAnchor.MiddleCenter);return;}
            Label(c,(orbit?"YAW  /  ":"VIEW  /  ")+angle+"°",.36f,.149f,.28f,.021f,12,TextAnchor.MiddleCenter);
            SliderTrack(c,"TSA.Controls.Content",EditorSliderName(e,"orbit"),.36f,.12f,.28f,.028f,angle/(float)values[values.Length-1]);
        }
        private bool TransformValue(Editor e,string key,int value,bool relative)
        {
            int old;
            switch(key){case "scale":old=e.Scale;break;case "rotation":old=e.Rotation;break;case "opacity":old=e.Opacity;break;case "x":old=e.X;break;case "y":old=e.Y;break;default:return false;}
            long n=relative?(long)old+value:value;
            switch(key)
            {
                case "scale":e.Scale=(int)Math.Max(1,Math.Min(500,n));break;
                case "rotation":e.Rotation=(int)((n%360+360)%360);break;
                case "opacity":e.Opacity=(int)Math.Max(0,Math.Min(100,n));break;
                case "x":if(e.Visual!=null&&e.VX<0)return false;e.X=(int)(e.Visual!=null?Math.Max(-e.VX,Math.Min(VW-1-e.VX,n)):Math.Max(-e.Area.Width,Math.Min(e.Area.Width,n)));break;
                case "y":if(e.Visual!=null&&e.VY<0)return false;e.Y=(int)(e.Visual!=null?Math.Max(-e.VY,Math.Min(VH-1-e.VY,n)):Math.Max(-e.Area.Height,Math.Min(e.Area.Height,n)));break;
            }
            return true;
        }
        private bool PreservePlacementBeforeSwitch(Editor e)
        {
            if(e.StageIsClear){e.Message="Apply or discard the staged clear before switching views.";return false;}
            if(!ActivePlaced(e))return true;
            return KeepActiveLayer(e);
        }
        [ConsoleCommand("tsa.editor")]
        private void EditorInput(ConsoleSystem.Arg arg)
        {
            var p=arg.Player(); Editor e;
            if(p==null||!editors.TryGetValue(p.userID,out e)||arg.GetString(0,"")!=e.Token)return;
            if(!EditorAllowed(p,e)){CloseEditor(p);return;}
            string op=arg.GetString(1,""),v=arg.GetString(2,"");e.Last=Time.realtimeSinceStartup;
            if(op=="close"||op=="moderation"&&e.Remote)
            {
                if((HasUnsaved(e)||e.Busy)&&!e.ConfirmClose){e.ConfirmClose=true;DrawEditor(p,e);return;}
                if(op=="moderation")OpenModeration(p,e.TargetId);else CloseEditor(p);return;
            }
            if(op=="canceljob")
            {
                Job job;if(jobs.TryGetValue(e.Owner,out job)&&job.Editor==e){Cancel(job);e.Message="Cancelling download...";UpdateEditorStatus(p,e);}return;
            }
            if(e.Busy||jobs.ContainsKey(p.userID))return;
            if(!EditorReady(p,e))return;
            e.ConfirmClose=false;
            if(op!="draft"||v!="delete")e.ConfirmDeleteDraft=false;
            if(op=="native"){StartNativeEditor(p,EditTarget(e),e.Remote,e);return;}
            if(op=="library"&&!e.Remote){OpenLibrary(p);return;}
            if(op=="url"){if(v.Length<=2048){e.Url=v;e.Message="URL saved. Press Load Image.";UpdateEditorStatus(p,e);}return;}
            if(op=="load"){if(e.RenderJob!=null){e.Message="Wait for preview before loading another image.";UpdateEditorStatus(p,e);return;}if(e.Layers.Count>=settings.MaxDraftLayers){e.Message="Layer limit reached. Apply or edit an existing layer.";UpdateEditorStatus(p,e);return;}StartEditorLoad(p,e);return;}
            if(op=="preview"||op=="clear"){StartRender(p,e,op=="clear");return;}
            if(op=="apply"){CommitEditor(p,e);DrawEditor(p,e);return;}
            if(op=="undo"||op=="redo")
            {
                if(HasUnsaved(e)){e.Message="Apply or discard the uncommitted design before changing saved history.";DrawEditor(p,e);return;}
                UndoEditor(p,e,op=="redo");DrawEditor(p,e);return;
            }
            int d;
            if(op=="draft"&&!e.Remote){StartDraftOperation(p,e,v);return;}
            if(op=="discard"){ResetDesign(e);e.Message="Uncommitted design discarded. Saved tattoos unchanged.";DrawEditor(p,e);return;}
            if(op=="discardactive"){ResetActive(e);if(e.Layers.Count==0&&!e.Reediting)e.LayerRegion=-1;Invalidate(e);ReleasePreview(e);e.Message="Active placement discarded.";DrawEditor(p,e);ScheduleVisualPreview(p,e);return;}
            if(op=="reedit"){BeginAppliedEdit(p,e);return;}
            if(op=="layerduplicate"){DuplicateActive(e);DrawEditor(p,e);ScheduleVisualPreview(p,e);return;}
            if(op=="layerkeep"){KeepActiveLayer(e);DrawEditor(p,e);ScheduleVisualPreview(p,e);return;}
            if(op=="layeredit"&&int.TryParse(v,out d)){SelectLayer(p,e,d);DrawEditor(p,e);ScheduleVisualPreview(p,e);return;}
            if(op=="layerdel"&&int.TryParse(v,out d)&&d>=0&&d<e.Layers.Count)
            {
                e.Layers.RemoveAt(d);if(e.LayerSlot>d)e.LayerSlot--;if(e.Layers.Count==0&&!ActivePlaced(e)&&!e.Reediting)e.LayerRegion=-1;
                Invalidate(e);ReleasePreview(e);e.Message="Layer removed from draft.";DrawEditor(p,e);ScheduleVisualPreview(p,e);return;
            }
            if(op=="censor"&&settings.EnablePreviewCensorship){e.CensorInverted=!e.CensorInverted;e.UiCrc=~e.PreviewCrc;DrawEditor(p,e);return;}
            if(op=="camerareset"&&e.Visual!=null&&e.PendingViewKey==null)
            {
                if(e.StageIsClear){e.Message="Apply or discard the staged clear first.";DrawEditor(p,e);return;}
                SetZoom(e,100);string view=DefaultModelView();
                if(view!=e.Side)QueueVisualChange(p,e,e.Gender,view,false);else{DrawEditor(p,e);ScheduleVisualPreview(p,e);}return;
            }
            if(op=="zoom"&&int.TryParse(v,out d)&&(d==100||d==150||d==200||d==400)){SetZoom(e,d);DrawEditor(p,e);if(!e.StageIsClear)ScheduleVisualPreview(p,e);return;}
            if(op=="view"&&!IsBareOrbit(v))return;
            if(op=="visual"||op=="uv"||op=="gender"&&e.Visual!=null&&(v=="male"||v=="female")||op=="view"&&e.Visual!=null&&IsModelView(v))
            {
                if((op=="view"&&v==e.Side)||(op=="gender"&&v==e.Gender))return;
                // A cold view is loaded asynchronously; preserve active placement only after success.
                if(op!="uv"){QueueVisualChange(p,e,op=="gender"?v:e.Gender,op=="view"?v:op=="gender"?OrbitKey(ViewAngle(e.Side),ViewPitch(e.Side)):DefaultModelView(),false);return;}
                if(!PreservePlacementBeforeSwitch(e)){DrawEditor(p,e);return;}
                if(op=="uv")
                {
                    Invalidate(e);ReleasePreview(e);e.Visual=null;e.Side="front";int n=e.LayerRegion<0?1:e.LayerRegion;e.Name=n==0?"head":"body";
                    e.Area=new Region{Texture=e.Name,Side=e.Side,Width=WidthFor(n),Height=HeightFor(n)};e.X=e.Y=0;e.Zoom=100;e.UiOpen=false;
                }
                DrawEditor(p,e);ScheduleVisualPreview(p,e);return;
            }
            if(op=="pick"&&e.Visual!=null&&int.TryParse(v,out d)&&d>=0&&d<VW*VH&&e.Visual.Pick[d]>=0)
            {
                int pickerRevision;
                if(!e.PickerReady||!int.TryParse(arg.GetString(3,""),out pickerRevision)||pickerRevision!=e.PickerRevision)return;
                int hit=HitLayer(e,d%VW,d/VW);
                if(hit>=0){SelectLayer(p,e,hit);DrawEditor(p,e);ScheduleVisualPreview(p,e);return;}
                int n=e.Visual.Pick[d]<VHead?0:1;if(!CanPickRegion(e,n)){DrawEditor(p,e);return;}
                e.VX=d%VW;e.VY=d/VW;e.X=e.Y=0;e.Area=new Region{Texture=n==0?"head":"body",Width=WidthFor(n),Height=HeightFor(n)};e.Name=e.Area.Texture;
                Invalidate(e);e.Message="Location selected. Load or adjust the image.";DrawEditor(p,e);ScheduleVisualPreview(p,e);return;
            }
            if(e.Visual!=null&&(op=="side"||op=="region"||op=="page"))return;
            if(op=="side"&&(v=="front"||v=="back")){e.Side=v;e.Page=0;DrawEditor(p,e);return;}
            if(op=="page"&&int.TryParse(v,out d)&&Math.Abs((long)d)==1){e.Page+=d;DrawEditor(p,e);return;}
            if(op=="region")
            {
                Region r=null;
                if(v=="head"||v=="body"){int n=v=="head"?0:1;r=new Region{Texture=v,Side=e.Side,Width=WidthFor(n),Height=HeightFor(n)};}
                else if(settings.Regions!=null&&SafeName(v))settings.Regions.TryGetValue(v,out r);
                if(!ValidRegion(r)||r.Side!=e.Side)return;
                if(e.StageIsClear){e.Message="Apply or discard the staged clear before changing UV regions.";DrawEditor(p,e);return;}
                if(!CanPickRegion(e,RegionIndex(r))){DrawEditor(p,e);return;}
                if(RegionIndex(e.Area)!=RegionIndex(r))ReleasePreview(e);e.Area=CopyRegion(r);e.Name=v;e.Scale=100;e.Rotation=e.X=e.Y=0;e.Opacity=100;
            }
            else if(op=="mode"){string mode;if(!TryMode(v,out mode))return;e.Mode=mode;}
            else if(op=="flip"&&(v=="x"||v=="y")){if(v=="x")e.FlipX=!e.FlipX;else e.FlipY=!e.FlipY;}
            else if(op=="reset"){e.Scale=e.Opacity=100;e.Rotation=e.X=e.Y=0;e.FlipX=e.FlipY=false;}
            else if(op=="step"||op=="value"){if(!int.TryParse(arg.GetString(3,""),NumberStyles.Integer,CultureInfo.InvariantCulture,out d)||op=="step"&&Math.Abs((long)d)>90||!TransformValue(e,v,d,op=="step"))return;if(op=="value"&&e.UiControlKeys.ContainsKey(v))e.UiControlKeys[v]=null;}
            else if(int.TryParse(v,out d)&&Math.Abs((long)d)==1){if(!TransformValue(e,op,d,true))return;}
            else return;
            Invalidate(e);e.Message="Placement changed. Accurate preview updating.";DrawEditor(p,e);ScheduleVisualPreview(p,e);
        }
        private void ScheduleVisualPreview(BasePlayer p,Editor e)
        {
            if(e.Closed||!CanRenderDesign(e))return;
            QueuePreview(p,e,false);
        }
        private void QueuePreview(BasePlayer p,Editor e,bool clear)
        {
            int revision=++e.DebounceRevision;
            if(e.PreviewTimer!=null)e.PreviewTimer.Destroy();
            e.PreviewTimer=timer.Once(debounceMs/1000f,()=>{e.PreviewTimer=null;Editor current;if(!stopping&&EditorAllowed(p,e)&&editors.TryGetValue(p.userID,out current)&&current==e&&!e.Closed&&e.DebounceRevision==revision&&!e.HasStage)StartRender(p,e,clear);});
        }
        private void StartEditorLoad(BasePlayer p,Editor e)
        {
            Uri uri; if(!TryUrl(e.Url,out uri)){e.Message="Enter a public HTTPS image URL and press Enter first.";DrawEditor(p,e);return;}
            float last,now=Time.realtimeSinceStartup;
            if(jobs.Count>=settings.MaxConcurrentImports || (cooldown.TryGetValue(p.userID,out last)&&now-last<settings.CooldownSeconds)){e.Message="Import limit or cooldown active.";DrawEditor(p,e);return;}
            if(!e.Reediting)e.Applied=null; // Independent imports start a new batch.
            cooldown[p.userID]=now;WakePump(cooldownPump); e.Busy=true;e.Message="Downloading source...";e.LastProgress=0;
            var j=new Job{Editor=e,ResizeMode=e.Mode,Background=new Color32(0,0,0,0)};jobs[p.userID]=j;
            DrawEditor(p,e);
            try{j.Routine=ServerMgr.Instance.StartCoroutine(Import(p,p.userID,j,null,uri));}catch(Exception ex){jobs.Remove(p.userID);DisposeRequest(j);e.Busy=false;e.Message="Could not start download: "+ex.Message;DrawEditor(p,e);}
        }
        private void LoadEditorSource(BasePlayer p,Editor e,byte[] raw)
        {
            string fmt,err;int w,h;Texture2D t=null;
            if(!InspectImage(raw,out fmt,out w,out h,out err)){e.Message=fmt+": "+err;return;}
            if((fmt=="JPEG"&&!settings.AllowJpegInput)||w>settings.MaxImageDimension||h>settings.MaxImageDimension||(long)w*h>Math.Min(settings.MaxSourcePixels,4194304)){e.Message="Source too large or format disabled. GUI limit: 4,194,304 pixels.";return;}
            try{
                if(SourceBytes(e,e.Source)+(long)w*h*4>settings.MaxEditorSourceMiB*1048576L)
                    throw new Exception("Source memory budget reached. Apply or remove layers first.");
                t=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if(!t.LoadImage(raw,false)||t.width!=w||t.height!=h)throw new Exception("Decode failed.");
                var pixels=t.GetPixels32();if(pixels==null||pixels.Length!=w*h)throw new Exception("Unexpected pixel count.");
                Invalidate(e);e.Source=pixels;e.SW=w;e.SH=h;e.SourceName=fmt+" "+w+"x"+h;e.Message=e.SourceName+" loaded. Select or adjust placement.";
            }
            catch(Exception ex){e.Message="Decode failed: "+ex.Message+". Previous source retained."; }finally{if(t!=null)UnityEngine.Object.Destroy(t);}
        }
        private Color32[] DecodeExisting(BasePlayer p,int region)
        {
            return DecodeExistingRaw(Existing(p,region),region);
        }
        private Color32[] DecodeExistingRaw(byte[] raw,int region)
        {
            int w=WidthFor(region),h=HeightFor(region);
            if(raw.Length==0)return new Color32[w*h];
            Texture2D t=null;
            try{t=new Texture2D(2,2,TextureFormat.RGBA32,false);if(!t.LoadImage(raw,false)||t.width>w||t.height>h)throw new Exception("Existing texture cannot be decoded.");var pix=t.GetPixels32();if(t.width==w&&t.height==h)return pix;throw new Exception("Existing texture is not native-sized. Export or replace it with a full-size texture before region editing.");}
            finally{if(t!=null)UnityEngine.Object.Destroy(t);}
        }
        private Color32[] GetCachedExisting(BasePlayer p,Editor e,int n)
        {
            uint crc=n==0?p.tattooHeadCrc:p.tattooBodyCrc;var pixels=n==0?e.CachedHead:e.CachedBody;
            if(crc==0)
            {
                // Shared immutable transparent canvas; projection always writes into a private work buffer.
                if(n==0){if(blankHead==null)blankHead=new Color32[VHead];e.CachedHead=null;return blankHead;}
                if(blankBody==null)blankBody=new Color32[VBody];e.CachedBody=null;return blankBody;
            }
            if(pixels!=null&&crc==(n==0?e.CachedHeadCrc:e.CachedBodyCrc))return pixels;
            long started=Stopwatch.GetTimestamp();pixels=DecodeExisting(p,n);mainDecodeTicks+=Stopwatch.GetTimestamp()-started;
            if(n==0){e.CachedHead=pixels;e.CachedHeadCrc=crc;}else{e.CachedBody=pixels;e.CachedBodyCrc=crc;}
            return pixels;
        }
        private sealed class RenderResult { public Color32[] Pixels;public byte[] Preview; }
        private void StartRender(BasePlayer p,Editor e,bool clear)
        {
            if(e.Closed||e.Busy||jobs.ContainsKey(p.userID)||!EditorReady(p,e))return;
            var target=EditTarget(e);
            if(e.Reediting&&LibraryLocked(e.Owner)){e.Applied=null;ResetDesign(e);e.Message="Applied editing unavailable during library review.";DrawEditor(p,e);return;}
            if(!DesignMatchesBase(e)){e.Message="Saved tattoos changed. Discard the design before starting over.";DrawEditor(p,e);return;}
            if(clear&&e.LayerRegion>=0){e.Message="Apply or discard the layer stack before clearing saved tattoos.";DrawEditor(p,e);return;}
            if(clear&&e.Visual!=null&&e.VX<0){e.Message="Select a body location before staging a clear.";DrawEditor(p,e);return;}
            if(!clear&&!CanRenderDesign(e)){e.Message="Load an image and select a location first.";DrawEditor(p,e);return;}
            if(!ValidRegion(e.Area))return;
            if(e.RenderJob!=null){e.RenderJob.Cancelled=true;e.PendingRender=true;e.PendingClear=clear;return;}
            CancelBasePreview(e);
            if(e.PreviewSnapshot&&(target.tattooHeadCrc!=e.PreviewHead||target.tattooBodyCrc!=e.PreviewBody))
                ReleasePreview(e);
            if(Volatile.Read(ref workerCount)>=workerLimit){e.StagePixels=null;e.StageClear=false;e.Message="Preview queued.";QueuePreview(p,e,clear);DrawEditor(p,e);return;}
            e.DebounceRevision++;if(e.PreviewTimer!=null){e.PreviewTimer.Destroy();e.PreviewTimer=null;}e.VisualRevision++;e.StagePixels=null;e.StageClear=false;e.StageIsClear=false;e.ApplyQueued=false;e.BaseHead=target.tattooHeadCrc;e.BaseBody=target.tattooBodyCrc;
            e.LastRender=Time.realtimeSinceStartup;e.RenderJob=new Job();DrawEditor(p,e);
            try{e.Render=ServerMgr.Instance.StartCoroutine(RenderEditor(p,e,clear,e.RenderJob));}catch(Exception ex){e.RenderJob=null;e.Message=ex.Message;DrawEditor(p,e);}
        }
        private readonly long[] renderCaptureLatency=new long[7],renderFallbackLatency=new long[7],renderPublishLatency=new long[7];
        private long renderCaptureMax,renderFallbackMax,renderPublishMax;
        private bool RenderInputsCurrent(BasePlayer p,Editor e,BasePlayer target,Job cancel,int revision,uint head,uint body)
        {return !cancel.Cancelled&&!e.Closed&&EditorAllowed(p,e)&&revision==e.VisualRevision&&target!=null&&target.tattooHeadCrc==head&&target.tattooBodyCrc==body;}
        private byte[] CaptureRenderRegion(BasePlayer target,int region)
        {
            long tick=Stopwatch.GetTimestamp();try{return Existing(target,region);}
            finally{long elapsed=Stopwatch.GetTimestamp()-tick;renderCaptureMax=Math.Max(renderCaptureMax,elapsed);RecordLatency(renderCaptureLatency,elapsed);}
        }
        private Color32[] FallbackRenderRegion(byte[] raw,int region)
        {
            long tick=Stopwatch.GetTimestamp();try{return DecodeExistingRaw(raw,region);}
            finally{long elapsed=Stopwatch.GetTimestamp()-tick;mainDecodeTicks+=elapsed;renderFallbackMax=Math.Max(renderFallbackMax,elapsed);RecordLatency(renderFallbackLatency,elapsed);}
        }
        private IEnumerator RenderEditor(BasePlayer p,Editor e,bool clear,Job cancel)
        {
            int revision=e.VisualRevision;bool completed=false;
            var target=EditTarget(e);
            try
            {
                int n=RegionIndex(e.Area),w=WidthFor(n),h=HeightFor(n);Color32[] original=null,other=null;string err=null;
                var visual=e.Visual;
                uint baseHead=e.BaseHead,baseBody=e.BaseBody;bool needHead=n==0||visual!=null,needBody=n==1||visual!=null;
                Color32[] headPixels=needHead?CachedPreviewRegion(e,baseHead,0):null,bodyPixels=needBody?CachedPreviewRegion(e,baseBody,1):null;
                // Re-edit against the immutable pre-Apply native texture; never cache it
                // under the current flattened texture CRC.
                var editing=e.Reediting?e.Applied:null;
                byte[] rawHead=null,rawBody=null;
                if(editing!=null&&n==0){headPixels=null;rawHead=editing.Base;}
                if(editing!=null&&n==1){bodyPixels=null;rawBody=editing.Base;}
                if(needHead&&headPixels==null&&rawHead==null)
                {
                    try{rawHead=CaptureRenderRegion(target,0);}catch(Exception ex){err=ex.Message;}
                    if(err!=null){e.Message=err;yield break;}yield return null;
                }
                if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                if(needBody&&bodyPixels==null&&rawBody==null)
                {
                    try{rawBody=CaptureRenderRegion(target,1);}catch(Exception ex){err=ex.Message;}
                    if(err!=null){e.Message=err;yield break;}yield return null;
                }
                if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                if(rawHead!=null||rawBody!=null)
                {
                    while(Volatile.Read(ref workerCount)>=workerLimit){if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;yield return null;}
                    bool managed=settings.EnableManagedPreviewPng;Task<PreviewDecodedPair> decode=null;
                    var rh=rawHead;var rb=rawBody;var ch=headPixels;var cb=bodyPixels;
                    Interlocked.Increment(ref workerCount);
                    try{decode=Task.Run(()=>{try{return cancel.Cancelled?null:DecodePreviewPair(rh,rb,ch,cb,managed);}finally{Interlocked.Decrement(ref workerCount);}});}
                    catch(Exception ex){Interlocked.Decrement(ref workerCount);err=ex.Message;}
                    if(decode==null){e.Message=err??"Could not start texture decoder.";yield break;}
                    decode.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                    while(!decode.IsCompleted){if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody)){cancel.Cancelled=true;yield break;}yield return null;}
                    if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                    PreviewDecodedPair decoded=null;try{decoded=decode.GetAwaiter().GetResult();}catch(Exception ex){err=ex.GetBaseException().Message;}
                    if(decoded==null){e.Message=err??"Texture decode cancelled.";yield break;}
                    headPixels=decoded.Head;bodyPixels=decoded.Body;
                }
                if(needHead&&headPixels==null)
                {
                    try{headPixels=FallbackRenderRegion(rawHead,0);}catch(Exception ex){err=ex.Message;}
                    if(err!=null){e.Message=err;yield break;}yield return null;
                }
                if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                if(needBody&&bodyPixels==null)
                {
                    try{bodyPixels=FallbackRenderRegion(rawBody,1);}catch(Exception ex){err=ex.Message;}
                    if(err!=null){e.Message=err;yield break;}yield return null;
                }
                if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                if(needHead&&(editing==null||n!=0))RememberPreviewRegion(e,baseHead,0,headPixels);
                if(needBody&&(editing==null||n!=1))RememberPreviewRegion(e,baseBody,1,bodyPixels);
                original=n==0?headPixels:bodyPixels;other=visual==null?null:n==0?bodyPixels:headPixels;
                if(original==null||(visual!=null&&other==null)){e.Message="Could not read existing tattoo.";yield break;}
                // Another worker may have been admitted during capture/decode.
                while(Volatile.Read(ref workerCount)>=workerLimit){if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;yield return null;}
                if(!RenderInputsCurrent(p,e,target,cancel,revision,baseHead,baseBody))yield break;
                var r=CopyRegion(e.Area);var active=SnapshotLayer(e);var layers=DesignLayers(e);
                int cropLeft=CropLeft(e),cropTop=CropTop(e),cropW=CropWidth(e),cropH=CropHeight(e);
                if(!clear&&layers.Length==0&&editing==null){e.Message="No placed layers.";yield break;}
                foreach(var layer in layers)if(RegionIndex(layer.Area)!=n){e.Message="Layer region conflict. Discard or choose the matching region.";yield break;}
                // At most one render per editor. StagePixels is cleared before this buffer can be reused.
                if(e.WorkPixels==null||e.WorkPixels.Length!=original.Length)e.WorkPixels=new Color32[original.Length];
                var scratch=e.WorkPixels;
                Interlocked.Increment(ref workerCount);
                var work=Task.Run(()=>{
                    long started=Stopwatch.GetTimestamp();
                    try{
                        if(cancel.Cancelled)return null;
                        Array.Copy(original,scratch,original.Length);var pixels=scratch;
                        Color32[] result=pixels;
                        if(clear)result=active.Map!=null?ProjectTattoo(pixels,n,active.Map,null,0,0,active.VX+active.X,active.VY+active.Y,active.Scale,active.Rotation,active.Opacity,active.Mode,true,cancel):Composite(pixels,w,h,r,null,0,0,active.Scale,active.Rotation,active.Opacity,active.X,active.Y,active.Mode,true,cancel);
                        else foreach(var layer in layers)
                        {
                            if(cancel.Cancelled)return null;
                            result=layer.Map!=null?ProjectTattoo(result,n,layer.Map,layer.Source,layer.SW,layer.SH,layer.VX+layer.X,layer.VY+layer.Y,layer.Scale,layer.Rotation,layer.Opacity,layer.Mode,false,cancel,layer.FlipX,layer.FlipY):Composite(result,w,h,layer.Area,layer.Source,layer.SW,layer.SH,layer.Scale,layer.Rotation,layer.Opacity,layer.X,layer.Y,layer.Mode,false,cancel,layer.FlipX,layer.FlipY);
                            if(result==null)return null;
                        }
                        if(result==null||cancel.Cancelled)return null;
                        int pw=visual!=null?cropW:n==0?512:1024,ph=visual!=null?cropH:512;
                        var rendered=visual!=null?CropPreview(MakeBodyPreview(visual,n==0?result:other,n==1?result:other),cropLeft,cropTop,cropW,cropH):ResizePixels(result,w,h,pw,ph,"stretch",new Color32(0,0,0,0),cancel);
                        if(rendered==null||cancel.Cancelled)return null;
                        var bytes=EncodeManagedPng(rendered,pw,ph,cancel);
                        if(bytes==null)return null;
                        Interlocked.Increment(ref renderCount);Interlocked.Add(ref renderTicks,Stopwatch.GetTimestamp()-started);
                        return new RenderResult{Pixels=result,Preview=bytes};
                    }finally{Interlocked.Decrement(ref workerCount);}
                });
                work.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                while(!work.IsCompleted){if(e.Closed||!EditorAllowed(p,e)||revision!=e.VisualRevision)cancel.Cancelled=true;yield return null;}
                if(cancel.Cancelled||e.Closed||!EditorAllowed(p,e)||revision!=e.VisualRevision)yield break;
                long publishTick=Stopwatch.GetTimestamp();
                try
                {
                    var result=work.GetAwaiter().GetResult();if(result==null)throw new Exception("Render cancelled.");
                    if(target.tattooHeadCrc!=e.BaseHead||target.tattooBodyCrc!=e.BaseBody)throw new Exception("Tattoo changed during render. Preview again.");
                    ReplacePreview(e,result.Preview);e.PreviewHead=e.BaseHead;e.PreviewBody=e.BaseBody;e.PreviewSnapshot=true;e.StagePixels=result.Pixels;e.StageIsClear=clear;e.StageClear=visual==null&&clear&&r.X==0&&r.Y==0&&r.Width==w&&r.Height==h;
                    e.Message=clear?"Clear staged. Press Apply to commit.":"Preview ready. Press Apply to export the staged pixels.";completed=true;
                }catch(Exception ex){e.StagePixels=null;e.Message="Preview failed: "+ex.GetBaseException().Message;}
                finally{long elapsed=Stopwatch.GetTimestamp()-publishTick;renderPublishMax=Math.Max(renderPublishMax,elapsed);RecordLatency(renderPublishLatency,elapsed);}
            }
            finally
            {
                e.Render=null;e.RenderJob=null;
                if(!e.Closed&&EditorAllowed(p,e))
                {
                    DrawEditor(p,e);
                    if(e.PendingRender){bool pc=e.PendingClear;e.PendingRender=false;QueuePreview(p,e,pc);}
                    else if(!completed&&revision!=e.VisualRevision)ScheduleVisualPreview(p,e);
                }
            }
        }
        private void ReplacePreview(Editor e,byte[] bytes)
        {
            if(e.PreviewCrc==FileStorage.ComputeCrc(bytes)&&e.PreviewCrc!=0)return;
            ReleasePreview(e);StoreEditorPreview(e,bytes);
        }
        // Managed PNG encoder: no Unity texture or GPU calls on worker threads.
        // Unity Color32 arrays are bottom-up. PNG scanlines are top-down.
        private static void Write32(Stream stream,uint n){stream.WriteByte((byte)(n>>24));stream.WriteByte((byte)(n>>16));stream.WriteByte((byte)(n>>8));stream.WriteByte((byte)n);}
        private static void PngChunk(Stream output,string type,byte[] data)
        {
            Write32(output,(uint)data.Length);byte[] name=System.Text.Encoding.ASCII.GetBytes(type);output.Write(name,0,4);output.Write(data,0,data.Length);
            uint crc=0xffffffffU;foreach(byte b in name)crc=CrcTable[(crc^b)&255]^(crc>>8);foreach(byte b in data)crc=CrcTable[(crc^b)&255]^(crc>>8);Write32(output,crc^0xffffffffU);
        }
        private static byte[] EncodeManagedPng(Color32[] pixels,int w,int h,Job cancel, bool optimal=false)
        {
            using(var idat=new MemoryStream())
            {
                idat.WriteByte(0x78);idat.WriteByte(0x01);uint adlerA=1,adlerB=0;
                using(var deflate=new DeflateStream(idat,optimal?System.IO.Compression.CompressionLevel.Optimal:System.IO.Compression.CompressionLevel.Fastest,true))
                {
                    var row=new byte[w*4+1];var up=new byte[w*4+1];var sub=new byte[w*4+1];var prev=new byte[w*4+1];var raw=new byte[w*4+1];
                    for(int y=h-1;y>=0;y--)
                    {
                        if(cancel.Cancelled)return null;
                        for(int x=0;x<w;x++){var c=pixels[y*w+x];int at=1+x*4;raw[at]=c.r;raw[at+1]=c.g;raw[at+2]=c.b;raw[at+3]=c.a;}
                        long cost0=0,cost1=0,cost2=0;row[0]=0;sub[0]=1;up[0]=2;
                        for(int i=1;i<raw.Length;i++)
                        {
                            byte b=raw[i];row[i]=b;sub[i]=unchecked((byte)(b-(i>4?raw[i-4]:0)));up[i]=unchecked((byte)(b-prev[i]));
                            cost0+=Math.Min((int)b,256-b);cost1+=Math.Min((int)sub[i],256-sub[i]);cost2+=Math.Min((int)up[i],256-up[i]);
                        }
                        byte[] best=cost1<cost0&&cost1<=cost2?sub:cost2<cost0?up:row;
                        deflate.Write(best,0,best.Length);
                        // Adler-32 modulo in bounded batches (NMAX=5552), rather than twice per byte.
                        for(int i=0;i<best.Length;){int end=Math.Min(i+5552,best.Length);while(i<end){adlerA+=best[i++];adlerB+=adlerA;}adlerA%=65521;adlerB%=65521;}
                        var swap=prev;prev=raw;raw=swap;
                    }
                }
                Write32(idat,(adlerB<<16)|adlerA);
                if(cancel.Cancelled)return null;
                using(var output=new MemoryStream())
                {
                    byte[] signature={137,80,78,71,13,10,26,10};output.Write(signature,0,8);
                    using(var header=new MemoryStream()){Write32(header,(uint)w);Write32(header,(uint)h);header.WriteByte(8);header.WriteByte(6);header.WriteByte(0);header.WriteByte(0);header.WriteByte(0);PngChunk(output,"IHDR",header.ToArray());}
                    PngChunk(output,"IDAT",idat.ToArray());PngChunk(output,"IEND",Empty);return output.ToArray();
                }
            }
        }
        private static Color32[] Composite(Color32[] dst,int w,int h,Region r,Color32[] src,int sw,int sh,int scale,int rot,int opacity,int ox,int oy,string mode,bool clear,Job cancel,bool flipX=false,bool flipY=false)
        {
            double sx=1,sy=1;
            if(!clear){sx=(double)r.Width/sw;sy=(double)r.Height/sh;if(mode!="stretch")sx=sy=mode=="crop"?Math.Max(sx,sy):Math.Min(sx,sy);sx*=scale/100.0;sy*=scale/100.0;}
            double a=rot*Math.PI/180,co=Math.Cos(a),si=Math.Sin(a),cx=r.X+r.Width*.5+ox,cy=r.Y+r.Height*.5+oy;int samples=clear?1:SampleCount(sx,sy);float op=opacity/100f;
            int left=r.X,top=r.Y,right=r.X+r.Width,bottom=r.Y+r.Height;
            if(!clear)
            {
                double halfW=sw*sx*.5,halfH=sh*sy*.5;
                double boundX=Math.Abs(co)*halfW+Math.Abs(si)*halfH+1;
                double boundY=Math.Abs(si)*halfW+Math.Abs(co)*halfH+1;
                left=Math.Max(left,(int)Math.Floor(cx-boundX));right=Math.Min(right,(int)Math.Ceiling(cx+boundX));
                top=Math.Max(top,(int)Math.Floor(cy-boundY));bottom=Math.Min(bottom,(int)Math.Ceiling(cy+boundY));
            }
            for(int y=top;y<bottom;y++)
            {
                if(cancel.Cancelled)return null;
                for(int x=left;x<right;x++)
                {
                    int at=(h-1-y)*w+x;if(clear){dst[at]=new Color32(0,0,0,0);continue;}
                    double dx=x+.5-cx,dy=y+.5-cy;
                    float sa=0,sr=0,sg=0,sb=0;
                    SampleTransform(src,sw,sh,co*dx+si*dy,-si*dx+co*dy,co,si,sx,sy,op,flipX,flipY,double.PositiveInfinity,samples,ref sa,ref sr,ref sg,ref sb);
                    if(sa<.001f)continue;var bg=dst[at];float ba=bg.a*(1-sa/255f),oa=sa+ba;
                    dst[at]=new Color32(ToByte((sr+ba*bg.r)/oa),ToByte((sg+ba*bg.g)/oa),ToByte((sb+ba*bg.b)/oa),ToByte(oa));
                }
            }return dst;
        }
        private void CommitEditor(BasePlayer p,Editor e)
        {
            if(!EditorReady(p,e))return;
            var target=EditTarget(e);
            if(e.Reediting&&(!AppliedMatches(e,target)||LibraryLocked(e.Owner))){e.Applied=null;ResetDesign(e);e.Message="Applied editing base is no longer available.";return;}
            if(!e.HasStage||e.RenderJob!=null||e.PendingRender||e.PreviewTimer!=null){e.Message="Render a current preview first.";return;}
            if(target.tattooHeadCrc!=e.BaseHead||target.tattooBodyCrc!=e.BaseBody){Invalidate(e);e.Message="Tattoo changed since preview. Render again.";return;}
            if(Volatile.Read(ref workerCount)>=workerLimit){e.ApplyQueued=true;WakePump(applyPump);e.Message="Apply queued.";return;}
            e.ApplyQueued=false;e.Busy=true;e.RenderJob=new Job();e.Message="Encoding final native texture...";
            try{e.Render=ServerMgr.Instance.StartCoroutine(CommitRoutine(p,e,e.RenderJob));}catch(Exception ex){e.Busy=false;e.RenderJob=null;e.Message=ex.Message;}
        }
        private void PollQueuedApplies()
        {
            if(stopping||Volatile.Read(ref workerCount)>=workerLimit)return;
            foreach(var e in FairSnapshot(applyScratch,editors.Values,ref applyCursor))
            {
                if(!e.ApplyQueued)continue;
                if(!EditorAllowed(e.Player,e)||!e.HasStage){e.ApplyQueued=false;continue;}
                if(e.Busy||e.RenderJob!=null)continue;
                if(!EditorReady(e.Player,e)){e.ApplyQueued=false;e.Message="Queued Apply cancelled: player or target is not ready.";DrawEditor(e.Player,e);continue;}
                e.ApplyQueued=false;CommitEditor(e.Player,e);DrawEditor(e.Player,e);
                break; // One queued apply start per admission.
            }
        }
        private IEnumerator CommitRoutine(BasePlayer p,Editor e,Job cancel)
        {
            try
            {
                int n=RegionIndex(e.Area),w=WidthFor(n),h=HeightFor(n);byte[] png=Empty;
                if(e.Reediting&&DesignLayers(e).Length==0)png=e.Applied.Base;
                else if(!e.StageClear)
                {
                    var pixels=e.StagePixels;Interlocked.Increment(ref workerCount);
                    var work=Task.Run(()=>{long started=Stopwatch.GetTimestamp();try{var pngBytes=EncodeManagedPng(pixels,w,h,cancel);if(pngBytes!=null&&pngBytes.Length>NativeLimit(n)&&!cancel.Cancelled)pngBytes=EncodeManagedPng(pixels,w,h,cancel,true);return pngBytes;}finally{Interlocked.Add(ref encodeTicks,Stopwatch.GetTimestamp()-started);Interlocked.Decrement(ref workerCount);}});
                    work.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                    while(!work.IsCompleted){if(e.Closed||!EditorAllowed(p,e))cancel.Cancelled=true;yield return null;}
                    if(cancel.Cancelled||e.Closed||!EditorAllowed(p,e))yield break;
                    string err=null;try{png=work.GetAwaiter().GetResult();}catch(Exception ex){err=ex.GetBaseException().Message;}
                    if(png==null||err!=null){e.Message="Export failed: "+(err??"cancelled");yield break;}
                }
                CommitBytes(p,e,n,png);
            }
            finally{e.Busy=false;e.Render=null;e.RenderJob=null;if(!e.Closed&&EditorAllowed(p,e))DrawEditor(p,e);}
        }
        private void CommitBytes(BasePlayer p,Editor e,int n,byte[] png)
        {
            var target=EditTarget(e);
            if(!EditorReady(p,e)||target.tattooHeadCrc!=e.BaseHead||target.tattooBodyCrc!=e.BaseBody){Invalidate(e);e.Message="Tattoo changed since preview. Render again.";return;}
            if(e.Reediting&&(!AppliedMatches(e,target)||LibraryLocked(e.Owner))){e.Applied=null;ResetDesign(e);e.Message="Applied editing base is no longer available.";return;}
            string reason;if(png.Length>0&&!ValidateNativePng(png,n,out reason)){e.Message="Output rejected: "+reason;return;}
            byte[] before;try{before=Existing(target,n);}catch(Exception ex){e.Message=ex.Message;return;}
            uint crc=png.Length==0?0U:FileStorage.ComputeCrc(png);
            if(crc==(n==0?target.tattooHeadCrc:target.tattooBodyCrc))
            {
                if(e.Reediting){var retained=DesignLayers(e);if(retained.Length==0)e.Applied=null;else e.Applied.Layers=retained;}
                ResetDesign(e);e.Message="No change; design matches saved tattoo.";return;
            }
            var appliedLayers=settings.EnableAppliedLayerEditing&&!e.Remote&&!e.StageIsClear&&!LibraryLocked(e.Owner)?DesignLayers(e):null;
            byte[] appliedBase=e.Reediting?e.Applied.Base:before;
            if(e.HistoryHead!=target.tattooHeadCrc||e.HistoryBody!=target.tattooBodyCrc){e.Undo.Clear();e.Redo.Clear();}
            if(e.Remote)AdminApply(p,target,n==0?png:null,n==1?png:null,"visual-apply",e.BaseHead,e.BaseBody,e);
            else Apply(p,n==0?png:null,n==1?png:null);
            if((n==0?target.tattooHeadCrc:target.tattooBodyCrc)!=crc||(n==0?target.tattooBodyCrc!=e.BaseBody:target.tattooHeadCrc!=e.BaseHead)){e.Message="Apply not confirmed. Inspect tattoo.";return;}
            e.Undo.Add(new HistoryEntry{Region=n,Data=before});e.Redo.Clear();TrimHistory(e);
            e.HistoryHead=target.tattooHeadCrc;e.HistoryBody=target.tattooBodyCrc;
            e.Applied=appliedLayers!=null&&appliedLayers.Length>0&&appliedLayers.Length<=settings.MaxDraftLayers?new AppliedLayerBatch{Region=n,Head=e.HistoryHead,Body=e.HistoryBody,Base=appliedBase,Layers=appliedLayers}:null;
            ResetDesign(e);e.Message=e.Applied!=null?"Tattoo applied. Edit Last Applied or Undo available.":"Tattoo applied. Undo available.";
        }
        private void TrimHistory(Editor e)
        {
            long size=0;foreach(var h in e.Undo)size+=h.Data.Length;foreach(var h in e.Redo)size+=h.Data.Length;
            while(e.Undo.Count+e.Redo.Count>historyLimit||size>historyBudget)
            {var list=e.Undo.Count>0?e.Undo:e.Redo;if(list.Count==0)break;size-=list[0].Data.Length;list.RemoveAt(0);}
        }
        private void UndoEditor(BasePlayer p,Editor e,bool redo)
        {
            if(!EditorReady(p,e))return;
            var target=EditTarget(e);
            if(e.RenderJob!=null){e.Message="Wait for preview before changing history.";return;}
            var from=redo?e.Redo:e.Undo;var to=redo?e.Undo:e.Redo;
            if(from.Count==0){e.Message=redo?"No redo available.":"No undo available.";return;}
            if(target.tattooHeadCrc!=e.HistoryHead||target.tattooBodyCrc!=e.HistoryBody){e.Applied=null;e.Undo.Clear();e.Redo.Clear();e.Message="Tattoo changed externally. History cleared.";return;}
            var entry=from[from.Count-1];int n=entry.Region;byte[] before;try{before=Existing(target,n);}catch(Exception ex){e.Message=ex.Message;return;}
            uint expected=entry.Data.Length==0?0:FileStorage.ComputeCrc(entry.Data),other=n==0?target.tattooBodyCrc:target.tattooHeadCrc;
            e.Applied=null; // Undo/redo changes the native base; never retain a stale editable batch.
            if(e.Remote)AdminApply(p,target,n==0?entry.Data:null,n==1?entry.Data:null,redo?"visual-redo":"visual-undo",e.HistoryHead,e.HistoryBody,e);
            else Apply(p,n==0?entry.Data:null,n==1?entry.Data:null);
            if((n==0?target.tattooHeadCrc:target.tattooBodyCrc)==expected&&(n==0?target.tattooBodyCrc:target.tattooHeadCrc)==other)
            {from.RemoveAt(from.Count-1);to.Add(new HistoryEntry{Region=n,Data=before});TrimHistory(e);e.HistoryHead=target.tattooHeadCrc;e.HistoryBody=target.tattooBodyCrc;Invalidate(e);ReleasePreview(e);e.Message=redo?"Edit restored.":"Previous texture restored.";}else e.Message="History restore not confirmed.";
        }


        // Personal library: server-owned texture snapshots only. No URL importing or
        // permissions inherited from the custom editor. No automatic radiation guess.
        private const string LibraryPerm="tattoosignartist.library.use", LibraryRoot="TSA.Library";
        private const int LibraryMagic=0x54534C42, LibraryHardBytes=64*1024*1024;
        private string libraryFolder;
        private bool libraryReady;
        private readonly Dictionary<ulong,LibraryUi> libraryUis=new Dictionary<ulong,LibraryUi>();
        private readonly Dictionary<ulong,ulong> recoveryCrcs=new Dictionary<ulong,ulong>();
        private readonly Dictionary<ulong,float> libraryActionCooldown=new Dictionary<ulong,float>();
        private long libraryTicks,libraryMax,libraryOperations;
        private sealed class LibraryPair
        {
            public byte[] Head,Body;
            private uint? headCrc,bodyCrc;
            public uint H {get{if(!headCrc.HasValue)headCrc=Head.Length==0?0U:FileStorage.ComputeCrc(Head);return headCrc.Value;}}
            public uint B {get{if(!bodyCrc.HasValue)bodyCrc=Body.Length==0?0U:FileStorage.ComputeCrc(Body);return bodyCrc.Value;}}
            public bool EmptyPair {get{return Head.Length==0&&Body.Length==0;}}
        }
        private sealed class LibraryVersion
        {
            public int Number;
            public long Ticks;
            public LibraryPair Pair;
            public bool HasHead,HasBody;
        }
        private sealed class LibraryDesign
        {
            public string Id,Name;
            public int Next=1;
            public readonly List<LibraryVersion> Versions=new List<LibraryVersion>();
        }
        private sealed class LibraryData
        {
            public readonly List<LibraryDesign> Designs=new List<LibraryDesign>();
        }
        private sealed class LibraryUi
        {
            public BasePlayer Actor;
            public ulong Target;
            public bool Admin;
            public string Token,Selected,Name="",Message="",Confirm="";
            public int Page,VersionPage;
            public LibraryPreview Preview;
            public float Last,ConfirmUntil,NextInput;
        }
        private void InitLibrary()
        {
            libraryFolder=Path.Combine(Oxide.Core.Interface.Oxide.DataDirectory,"TattooSignArtist","library");
            try{Directory.CreateDirectory(libraryFolder);libraryReady=true;}
            catch(Exception ex){libraryReady=false;PrintError("Tattoo library storage unavailable: "+ex.Message);}
        }
        private string LibraryDir(ulong id){return Path.Combine(libraryFolder,id.ToString(CultureInfo.InvariantCulture));}
        private string LibraryPath(ulong id,string file){return Path.Combine(LibraryDir(id),file);}
        private bool LibraryLocked(ulong id){return !libraryReady||File.Exists(LibraryPath(id,"review.lock"));}
        private bool LibraryPermission(BasePlayer p)
        {
            return settings.EnableTattooLibrary&&!stopping&&libraryReady&&p!=null&&p.IsConnected&&!ImportBanned(p.userID)
                &&permission.UserHasPermission(p.UserIDString,LibraryPerm);
        }
        private bool LibraryAllowed(BasePlayer p){return LibraryPermission(p)&&!LibraryLocked(p.userID);}
        private bool LibraryCanCapture(BasePlayer p)
        {return LibraryAllowed(p)&&TargetReady(p)&&!RemoteLocked(p.userID);}
        private bool LibrarySafe(BasePlayer p)
        {
            if(!LibraryCanCapture(p)||jobs.ContainsKey(p.userID)||editors.ContainsKey(p.userID)||p.IsWounded())return false;
            foreach(var player in ModerationPlayers())if(player.TattooArtist==p)return false;
            return true;
        }
        private void LibraryTiming(long start)
        {long t=Stopwatch.GetTimestamp()-start;libraryTicks+=t;libraryMax=Math.Max(libraryMax,t);libraryOperations++;}
        private static bool LibraryNameValid(string name)
        {
            if(string.IsNullOrWhiteSpace(name)||name.Length>40||name!=name.Trim())return false;
            foreach(char c in name)if(!char.IsLetterOrDigit(c)&&c!=' '&&c!='-'&&c!='_')return false;
            return true;
        }
        private static byte[] ReadLibraryBytes(BinaryReader r,int count)
        {
            if(count<0||count>r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException("Invalid library record length.");
            var b=r.ReadBytes(count);if(b.Length!=count)throw new EndOfStreamException();return b;
        }
        private static byte[] ReadLibraryTexture(BinaryReader r,int limit)
        {
            int n=r.ReadInt32();uint checksum=r.ReadUInt32();
            if(n<0||n>limit)throw new InvalidDataException("Invalid library texture size.");
            var b=ReadLibraryBytes(r,n);if(Crc(b,0,b.Length)!=checksum)throw new InvalidDataException("Library texture checksum mismatch.");
            return b;
        }
        private static void WriteLibraryTexture(BinaryWriter w,byte[] b)
        {w.Write(b.Length);w.Write(Crc(b,0,b.Length));w.Write(b);}
        private static void CheckLibraryPair(LibraryPair pair)
        {
            if(!ValidAdminTexture(pair.Head,0)||!ValidAdminTexture(pair.Body,1)
                ||pair.Head.Length!=0&&pair.H==0||pair.Body.Length!=0&&pair.B==0)
                throw new InvalidDataException("Invalid native texture; nothing applied.");
        }
        private LibraryPair CaptureLibraryPair(BasePlayer p)
        {
            var pair=new LibraryPair{Head=Existing(p,0),Body=Existing(p,1)};CheckLibraryPair(pair);return pair;
        }
        private LibraryData ReadLibrary(ulong id,bool metadataOnly=false)
        {
            if(!libraryReady)throw new IOException("Library storage unavailable.");
            var data=new LibraryData();string path=LibraryPath(id,"designs.bin");
            if(!File.Exists(path))return data;
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var r=new BinaryReader(fs))
            {
                if(fs.Length>LibraryHardBytes||r.ReadInt32()!=LibraryMagic||r.ReadInt32()!=1)throw new InvalidDataException("Unknown or oversized library.");
                int count=r.ReadInt32();
                if(count<0||count>2000)throw new InvalidDataException("Invalid texture table.");
                var textures=new List<byte[]>(count);var sizes=new List<int>(count);
                for(int i=0;i<count;i++)
                {
                    if(metadataOnly)
                    {
                        int size=r.ReadInt32();r.ReadUInt32();
                        if(size<0||size>NativeLimit(1)||size>fs.Length-fs.Position)throw new InvalidDataException("Invalid texture table length.");
                        sizes.Add(size);fs.Seek(size,SeekOrigin.Current);textures.Add(null);
                    }
                    else {var bytes=ReadLibraryTexture(r,NativeLimit(1));textures.Add(bytes);sizes.Add(bytes.Length);}
                }
                int n=r.ReadInt32();if(n<0||n>50)throw new InvalidDataException("Invalid design count.");
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var ids=new HashSet<string>();
                for(int i=0;i<n;i++)
                {
                    var d=new LibraryDesign{Id=new Guid(ReadLibraryBytes(r,16)).ToString("N"),Name=r.ReadString(),Next=r.ReadInt32()};
                    if(!LibraryNameValid(d.Name)||!names.Add(d.Name)||!ids.Add(d.Id)||d.Next<2)throw new InvalidDataException("Invalid design metadata.");
                    int versions=r.ReadInt32();if(versions<1||versions>20)throw new InvalidDataException("Invalid version count.");
                    int last=0;
                    for(int v=0;v<versions;v++)
                    {
                        int number=r.ReadInt32();long ticks=r.ReadInt64();int h=r.ReadInt32(),b=r.ReadInt32();
                        if(number<=last||number>=d.Next||ticks<DateTime.MinValue.Ticks||ticks>DateTime.MaxValue.Ticks
                           ||h<0||h>=count||b<0||b>=count||sizes[h]>NativeLimit(0))
                            throw new InvalidDataException("Invalid version metadata.");
                        d.Versions.Add(new LibraryVersion{Number=number,Ticks=ticks,HasHead=sizes[h]>0,HasBody=sizes[b]>0,Pair=metadataOnly?null:new LibraryPair{Head=textures[h],Body=textures[b]}});last=number;
                    }
                    data.Designs.Add(d);
                }
                if(fs.Position!=fs.Length)throw new InvalidDataException("Trailing library bytes.");
            }
            return data;
        }
        private static int LibraryTextureIndex(byte[] bytes,List<byte[]> textures,Dictionary<string,int> index)
        {
            string key;
            using(var sha=System.Security.Cryptography.SHA256.Create())key=Convert.ToBase64String(sha.ComputeHash(bytes));
            int at;if(index.TryGetValue(key,out at))
            {
                var old=textures[at];if(old.Length!=bytes.Length)throw new InvalidDataException("Texture digest collision.");
                for(int i=0;i<bytes.Length;i++)if(old[i]!=bytes[i])throw new InvalidDataException("Texture digest collision.");
                return at;
            }
            at=textures.Count;index.Add(key,at);textures.Add(bytes);return at;
        }
        private static void WriteLibraryStream(Stream stream,LibraryData data,long limit)
        {
            var textures=new List<byte[]>();var index=new Dictionary<string,int>();var refs=new List<int>();
            foreach(var d in data.Designs)foreach(var v in d.Versions)
            {refs.Add(LibraryTextureIndex(v.Pair.Head,textures,index));refs.Add(LibraryTextureIndex(v.Pair.Body,textures,index));}
            long estimate=16;foreach(var t in textures)estimate+=8L+t.Length;
            foreach(var d in data.Designs)estimate+=256L+20L*d.Versions.Count;
            if(estimate>limit)throw new InvalidDataException("Design storage limit reached. Delete an older design or version.");
            using(var w=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
            {
                w.Write(LibraryMagic);w.Write(1);w.Write(textures.Count);
                foreach(var t in textures)WriteLibraryTexture(w,t);
                w.Write(data.Designs.Count);int at=0;
                foreach(var d in data.Designs)
                {
                    w.Write(Guid.ParseExact(d.Id,"N").ToByteArray());w.Write(d.Name);w.Write(d.Next);w.Write(d.Versions.Count);
                    foreach(var v in d.Versions){w.Write(v.Number);w.Write(v.Ticks);w.Write(refs[at++]);w.Write(refs[at++]);}
                }
                w.Flush();if(stream.Length>limit)throw new InvalidDataException("Design storage limit reached.");
            }
        }
        private void WriteLibrary(ulong id,LibraryData data,bool shrinking=false)
        {
            long limit=shrinking?LibraryHardBytes:(long)settings.MaxLibraryMiB*1048576;
            Directory.CreateDirectory(LibraryDir(id));
            AtomicWrite(LibraryPath(id,"designs.bin"),stream=>WriteLibraryStream(stream,data,limit));
            InvalidateLibraryPreviews(id);
        }
        private static LibraryDesign FindLibraryDesign(LibraryData data,string key)
        {foreach(var d in data.Designs)if(d.Id==key||string.Equals(d.Name,key,StringComparison.OrdinalIgnoreCase))return d;return null;}
        private static LibraryVersion FindLibraryVersion(LibraryDesign d,int number)
        {if(d==null)return null;foreach(var v in d.Versions)if(v.Number==number)return v;return null;}
        private void SaveLibraryDesign(BasePlayer p,LibraryData data,string name)
        {
            if(!LibrarySafe(p))throw new InvalidOperationException("Library unavailable while editing, banned, or under review.");
            if(!LibraryNameValid(name))throw new InvalidDataException("Name: 1-40 letters, numbers, spaces, hyphens or underscores.");
            var pair=CaptureLibraryPair(p);if(pair.EmptyPair)throw new InvalidDataException("There are no tattoos to save.");
            LibraryDesign d=null;foreach(var item in data.Designs)if(string.Equals(item.Name,name,StringComparison.OrdinalIgnoreCase)){d=item;break;}
            if(d==null)
            {
                if(data.Designs.Count>=settings.MaxLibraryDesigns)throw new InvalidDataException("Design limit reached.");
                d=new LibraryDesign{Id=Guid.NewGuid().ToString("N"),Name=name};data.Designs.Add(d);
            }
            if(d.Versions.Count>=settings.MaxLibraryVersions)throw new InvalidDataException("Version limit reached. Delete an older version.");
            if(d.Next==int.MaxValue)throw new InvalidDataException("Version number exhausted.");
            d.Versions.Add(new LibraryVersion{Number=d.Next++,Ticks=DateTime.UtcNow.Ticks,Pair=pair});
            WriteLibrary(p.userID,data);
            TrySaveRecovery(p,pair);
        }
        private void WriteLibraryPair(ulong id,string file,LibraryPair pair,uint expectedH=0,uint expectedB=0)
        {
            Directory.CreateDirectory(LibraryDir(id));
            AtomicWrite(LibraryPath(id,file),stream=>{
                using(var w=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
                {
                    w.Write(LibraryMagic);w.Write(1);w.Write(expectedH);w.Write(expectedB);
                    WriteLibraryTexture(w,pair.Head);WriteLibraryTexture(w,pair.Body);
                }
            });
            InvalidateLibraryPreviews(id);
        }
        private sealed class LibrarySnapshot
        {
            public LibraryPair Pair;
            public uint ExpectedH,ExpectedB;
        }
        private LibrarySnapshot ReadLibrarySnapshotRaw(ulong id,string file)
        {
            using(var fs=new FileStream(LibraryPath(id,file),FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var r=new BinaryReader(fs))
            {
                if(fs.Length>32L+NativeLimit(0)+NativeLimit(1)||r.ReadInt32()!=LibraryMagic||r.ReadInt32()!=1)throw new InvalidDataException("Invalid recovery file.");
                uint h=r.ReadUInt32(),b=r.ReadUInt32();
                var pair=new LibraryPair{Head=ReadLibraryTexture(r,NativeLimit(0)),Body=ReadLibraryTexture(r,NativeLimit(1))};
                if(fs.Position!=fs.Length)throw new InvalidDataException("Trailing recovery bytes.");
                return new LibrarySnapshot{Pair=pair,ExpectedH=h,ExpectedB=b};
            }
        }
        private LibraryPair ReadLibraryPair(ulong id,string file,out uint expectedH,out uint expectedB)
        {
            var snapshot=ReadLibrarySnapshotRaw(id,file);
            expectedH=snapshot.ExpectedH;expectedB=snapshot.ExpectedB;
            CheckLibraryPair(snapshot.Pair);return snapshot.Pair;
        }
        private void TrySaveRecovery(BasePlayer p,LibraryPair pair=null)
        {
            if(!settings.LibraryAutoSave||!LibraryAllowed(p)||p.net==null||FileStorage.server==null)return;
            long start=Stopwatch.GetTimestamp();
            try
            {
                if(p.tattooHeadCrc==0&&p.tattooBodyCrc==0)return;
                ulong key=((ulong)p.tattooHeadCrc<<32)|p.tattooBodyCrc,prior;
                if(recoveryCrcs.TryGetValue(p.userID,out prior)&&key==prior&&File.Exists(LibraryPath(p.userID,"recovery.bin")))return;
                if(pair==null)pair=CaptureLibraryPair(p);
                if(pair.H!=p.tattooHeadCrc||pair.B!=p.tattooBodyCrc||pair.EmptyPair)return;
                WriteLibraryPair(p.userID,"recovery.bin",pair);recoveryCrcs[p.userID]=key;
            }
            catch(Exception ex){PrintWarning("Library auto-save failed for "+p.userID+": "+ex.GetBaseException().Message);}
            finally{LibraryTiming(start);}
        }
        private string WearLibraryPair(BasePlayer p,LibraryPair pair,bool undo=false)
        {
            if(!LibrarySafe(p))throw new InvalidOperationException("Finish active editors/imports or resolve library restrictions first.");
            CheckLibraryPair(pair);uint h=pair.H,b=pair.B;
            if(p.tattooHeadCrc==h&&p.tattooBodyCrc==b)return "Already wearing this tattoo.";
            var before=CaptureLibraryPair(p);
            // Persist rollback before touching native textures. Undo is valid only
            // while the exact expected post-apply CRCs are still worn.
            if(!undo)WriteLibraryPair(p.userID,"undo.bin",before,h,b);
            if(!LibrarySafe(p)||p.tattooHeadCrc!=before.H||p.tattooBodyCrc!=before.B)throw new InvalidOperationException("Tattoo state changed; retry.");
            p.ApplyTattoo(p,pair.Head,pair.Body);
            if(p.tattooHeadCrc!=h||p.tattooBodyCrc!=b)throw new InvalidOperationException("Native apply not confirmed. Inspect current tattoos before retrying.");
            if(undo){File.Delete(LibraryPath(p.userID,"undo.bin"));InvalidateLibraryPreviews(p.userID);}
            TrySaveRecovery(p,pair);
            return undo?"Previous tattoo restored.":"Tattoo applied. Undo last apply is available.";
        }
        private string RestoreLibrary(BasePlayer p,bool undo)
        {
            if(!LibrarySafe(p))throw new InvalidOperationException("Library restoration is currently unavailable.");
            string file=undo?"undo.bin":"recovery.bin";
            if(!File.Exists(LibraryPath(p.userID,file)))throw new InvalidOperationException(undo?"No library undo available.":"No auto-save available. Save your current tattoos first.");
            uint h,b;var pair=ReadLibraryPair(p.userID,file,out h,out b);
            if(undo&&(p.tattooHeadCrc!=h||p.tattooBodyCrc!=b))throw new InvalidOperationException("Tattoo changed since library apply. Undo is no longer valid.");
            return WearLibraryPair(p,pair,undo);
        }
        private void OnPlayerRespawned(BasePlayer p)
        {
            if(p==null||!settings.LibraryRestoreOnRespawn)return;
            timer.Once(1f,()=>{
                if(!settings.LibraryRestoreOnRespawn||!LibrarySafe(p)||libraryUis.ContainsKey(p.userID)||p.tattooHeadCrc!=0||p.tattooBodyCrc!=0||!File.Exists(LibraryPath(p.userID,"recovery.bin")))return;
                long started=Stopwatch.GetTimestamp();
                try{ChatReply(p,QueueLibraryIo(p,p.userID,new[]{"restore"}));}
                catch(Exception ex){ChatReply(p,"Automatic library recovery failed: "+ex.GetBaseException().Message);}
                finally{LibraryTiming(started);}
            });
        }
        // A persistent moderation quarantine covers ALL personal versions, undo and
        // auto-save, even after reload or config changes. Admin backups are separate.
        private void QuarantineLibrary(ulong id,bool force=false)
        {
            if(!libraryReady)throw new IOException("Library storage unavailable; moderation cannot safely invalidate saved tattoos.");
            // Review invalidates session-only editable artwork even if no library exists.
            Editor active;if(editors.TryGetValue(id,out active)&&!active.Remote&&(active.Applied!=null||active.Reediting))CloseEditorSession(active);
            InvalidateLibraryPreviews(id);
            string dir=LibraryDir(id);Directory.CreateDirectory(dir);
            var files=Directory.GetFiles(dir);
            bool has=false;foreach(string path in files)
            {
                string name=Path.GetFileName(path);
                if(name=="designs.bin"||name=="recovery.bin"||name=="undo.bin"||name=="review.lock"){has=true;break;}
            }
            if(!has&&!force)return;
            string marker=LibraryPath(id,"review.lock");
            if(!File.Exists(marker))
            {
                AtomicWrite(marker,stream=>{byte[] stamp=System.Text.Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("o"));stream.Write(stamp,0,stamp.Length);});
                foreach(var p in BasePlayer.activePlayerList)if(p.userID==id&&p.IsConnected)
                    ChatReply(p,"Your saved tattoos are under moderator review; personal recovery is temporarily locked.");
            }
            recoveryCrcs.Remove(id);
            foreach(var ui in new List<LibraryUi>(libraryUis.Values))if(ui.Target==id&&!ui.Admin)CloseLibrary(ui.Actor);
        }
        private string PurgeLibrary(ulong id)
        {
            QuarantineLibrary(id,true);InvalidateLibraryPreviews(id);
            foreach(string file in new[]{"designs.bin","recovery.bin","undo.bin"})File.Delete(LibraryPath(id,file));
            recoveryCrcs.Remove(id);File.Delete(LibraryPath(id,"review.lock"));
            return "All personal saved designs, recovery and undo deleted; library released.";
        }
        private string ReleaseLibrary(ulong id)
        {
            if(!libraryReady)throw new IOException("Library storage unavailable.");
            if(NativeBusy(id)||RemoteLocked(id)||jobs.ContainsKey(id))throw new InvalidOperationException("Finish the target tattoo session before releasing saved designs.");
            // Explicit moderator approval of all retained snapshots.
            InvalidateLibraryPreviews(id);File.Delete(LibraryPath(id,"review.lock"));return "Library released; all retained snapshots are authorized for personal restoration.";
        }
        private string DeleteLibraryVersion(ulong id,LibraryData data,string key,int number)
        {
            var d=FindLibraryDesign(data,key);if(d==null)throw new InvalidDataException("Design not found.");
            if(number==0)data.Designs.Remove(d);
            else
            {
                var v=FindLibraryVersion(d,number);if(v==null)throw new InvalidDataException("Version not found.");
                d.Versions.Remove(v);if(d.Versions.Count==0)data.Designs.Remove(d);
            }
            WriteLibrary(id,data,true);return number==0?"Design deleted.":"Version deleted.";
        }
        private void CloseLibrary(BasePlayer p)
        {
            if(p==null)return;LibraryUi ui;if(libraryUis.TryGetValue(p.userID,out ui))CloseLibraryPreview(ui);libraryUis.Remove(p.userID);
            if(p.IsConnected)CuiHelper.DestroyUi(p,LibraryRoot);
        }
        private void PruneLibraries()
        {
            foreach(var ui in Snapshot(libraryPruneScratch,libraryUis.Values))
            {
                if(ui.Actor==null){CloseLibraryPreview(ui);foreach(var kv in new List<KeyValuePair<ulong,LibraryUi>>(libraryUis))if(kv.Value==ui)libraryUis.Remove(kv.Key);continue;}
                if(!ui.Actor.IsConnected||Time.realtimeSinceStartup-ui.Last>600f||
                    (ui.Admin?!CanModerate(ui.Actor):!LibraryAllowed(ui.Actor)))CloseLibrary(ui.Actor);
            }
        }
        private void OpenLibrary(BasePlayer p,ulong target=0,bool admin=false)
        {
            if(p==null||!p.IsConnected)return;
            if(admin?!CanModerate(p):!LibraryAllowed(p))
            {ChatReply(p,LibraryLocked(p.userID)?"Tattoo library under review or unavailable.":"Tattoo library access requires "+LibraryPerm+".");return;}
            if(NativeBusy(p.userID)||p.HasTattooArtist()||jobs.ContainsKey(p.userID)){ChatReply(p,"Finish your native session or active import first.");return;}
            Editor e;
            if(editors.TryGetValue(p.userID,out e)&&(e.Busy||HasUnsaved(e)||e.RenderJob!=null||e.PendingRender))
            {ChatReply(p,"Apply or discard the pending Creative Studio design first.");return;}
            if(!libraryUis.ContainsKey(p.userID)&&libraryUis.Count>=settings.MaxOpenLibraries)
            {admissionRejected++;ChatReply(p,"Library interface capacity reached. Try again shortly.");return;}
            CloseEditor(p);CloseModeration(p);CloseLibrary(p);
            var ui=new LibraryUi{Actor=p,Target=admin?target:p.userID,Admin=admin,Last=Time.realtimeSinceStartup};
            libraryUis[p.userID]=ui;RecordCapacity();WakePump(libraryPrunePump);DrawLibrary(ui);
        }
        private void LibraryLabel(CuiElementContainer c,string text,float x,float y,float w,float h,int size=14)
        {
            c.Add(new CuiLabel{Text={Text=ThemeLabelText(text),FontSize=size,Align=TextAnchor.MiddleLeft,Color=ThemeSection(text)?UiAccent:size<=12?UiMuted:UiText},
                RectTransform={AnchorMin=A(x,y),AnchorMax=A(x+w,y+h)}},LibraryRoot);
        }
        private void LibraryButton(CuiElementContainer c,LibraryUi ui,string label,string cmd,float x,float y,float w,float h,bool danger=false,bool active=false)
        {
            ThemeButton(c,LibraryRoot,label,"tsa.library "+ui.Token+" "+cmd,LibraryButtonColor(cmd,danger,active),x,y,w,h,cmd.StartsWith("select ",StringComparison.Ordinal));
        }
        private void DrawLibrary(LibraryUi ui)
        {
            var p=ui.Actor;if(p==null||!p.IsConnected)return;
            if(ui.Admin?!CanModerate(p):!LibraryAllowed(p)){CloseLibrary(p);return;}
            if(ui.Preview!=null){DrawLibraryPreview(ui);return;}
            ui.Token=Guid.NewGuid().ToString("N");
            var c=new CuiElementContainer();
            c.Add(new CuiPanel{Image={Color=UiBackground},RectTransform={AnchorMin="0.07 0.07",AnchorMax="0.93 0.93"},CursorEnabled=true,KeyboardEnabled=true},"Overlay",LibraryRoot);
            ThemeBackdrop(c,LibraryRoot,.07f,.07f,.93f,.93f);
            ThemeHeader(c,LibraryRoot,.914f);
            ThemePanel(c,LibraryRoot,LibraryRoot+".Theme.Summary",.020f,.857f,.980f,.905f,UiHeader);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Designs",.020f,.072f,.370f,.852f);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Versions",.375f,.273f,.980f,.852f);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Recovery",.375f,.070f,.980f,.265f);
            LibraryLabel(c,ThemeTitle(ui.Admin?"LIBRARY MODERATION":"TATTOO LIBRARY"),.035f,.925f,ui.Admin ? .65f : .78f,.05f,20);
            LibraryButton(c,ui,"CLOSE","close",.86f,.925f,.105f,.045f);
            if(ui.Admin)LibraryButton(c,ui,"MODERATION","moderation",.70f,.925f,.15f,.045f);
            try
            {
                var data=ReadLibrary(ui.Target,true);bool locked=LibraryLocked(ui.Target);
                LibraryLabel(c,(ui.Admin?"TARGET: "+ui.Target+" | ":"")+"Saved designs: "+data.Designs.Count+" | "+(locked?"UNDER REVIEW":"AVAILABLE"),.035f,.87f,.91f,.04f,14);
                LibraryLabel(c,ui.Admin?"01   PLAYER DESIGNS":"01   YOUR DESIGNS",.035f,.81f,.35f,.04f,15);
                int pageMax=Math.Max(0,(data.Designs.Count-1)/7);ui.Page=Math.Max(0,Math.Min(pageMax,ui.Page));
                var selected=FindLibraryDesign(data,ui.Selected);
                if(selected==null&&data.Designs.Count>0){selected=data.Designs[ui.Page*7];ui.Selected=selected.Id;ui.VersionPage=0;}
                for(int i=0;i<7&&ui.Page*7+i<data.Designs.Count;i++)
                {
                    var d=data.Designs[ui.Page*7+i];
                    LibraryButton(c,ui,d.Name+"   ("+d.Versions.Count+")","select "+d.Id,.035f,.74f-i*.07f,.32f,.06f,false,d==selected);
                }
                if(pageMax>0)
                {
                    LibraryButton(c,ui,"<","prev",.035f,.245f,.09f,.045f);
                    LibraryLabel(c,(ui.Page+1)+" / "+(pageMax+1),.14f,.245f,.10f,.045f);
                    LibraryButton(c,ui,">","next",.265f,.245f,.09f,.045f);
                }
                if(!ui.Admin)
                {
                    LibraryLabel(c,"NEW DESIGN NAME (press Enter)",.035f,.19f,.32f,.035f,12);
                    ThemeInput(c,LibraryRoot,"TSA.Library.Name",.035f,.14f,.32f,.045f);
                    c.Add(new CuiElement{Parent="TSA.Library.Name",Components={new CuiInputFieldComponent{Text=ui.Name,Command="tsa.library "+ui.Token+" name",CharsLimit=40,FontSize=13,Align=TextAnchor.MiddleLeft,Color=UiText,NeedsKeyboard=true},new CuiRectTransformComponent{AnchorMin="0.02 0",AnchorMax="0.98 1"}}});
                    LibraryButton(c,ui,"SAVE CURRENT TATTOOS","save",.035f,.085f,.32f,.045f,false,true);
                }
                LibraryLabel(c,"02   VERSION HISTORY",.385f,.81f,.58f,.04f,15);
                if(selected!=null)
                {
                    LibraryLabel(c,selected.Name,.385f,.755f,.40f,.04f,17);
                    LibraryButton(c,ui,"DELETE DESIGN","deleteall "+selected.Id,.795f,.755f,.17f,.045f,true);
                    int vMax=Math.Max(0,(selected.Versions.Count-1)/5);ui.VersionPage=Math.Max(0,Math.Min(vMax,ui.VersionPage));
                    for(int i=0;i<5&&ui.VersionPage*5+i<selected.Versions.Count;i++)
                    {
                        var v=selected.Versions[selected.Versions.Count-1-ui.VersionPage*5-i];float y=.685f-i*.080f;
                        ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Version."+i,.380f,y-.028f,.975f,y+.049f);
                        LibraryLabel(c,"v"+v.Number+(v==selected.Versions[selected.Versions.Count-1]?"  <color=#FA6345>LATEST</color>":""),.385f,y+.017f,.24f,.027f,12);
                        LibraryLabel(c,new DateTime(v.Ticks,DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm")+" UTC",.385f,y-.005f,.24f,.022f,11);
                        LibraryLabel(c,"Head: "+(v.HasHead?"Yes":"No")+"   Body: "+(v.HasBody?"Yes":"No"),.385f,y-.028f,.24f,.023f,11);
                        LibraryButton(c,ui,"PREVIEW","preview "+selected.Id+" "+v.Number,ui.Admin ? .745f : .635f,y,.105f,.05f,false,true);
                        if(!ui.Admin)LibraryButton(c,ui,"WEAR","wear "+selected.Id+" "+v.Number,.745f,y,.105f,.05f,false,true);
                        LibraryButton(c,ui,"DELETE","delete "+selected.Id+" "+v.Number,.86f,y,.105f,.05f,true);
                    }
                    if(vMax>0)
                    {
                        LibraryButton(c,ui,"<","vprev",.385f,.285f,.085f,.04f);
                        LibraryLabel(c,(ui.VersionPage+1)+" / "+(vMax+1),.49f,.285f,.11f,.04f);
                        LibraryButton(c,ui,">","vnext",.61f,.285f,.085f,.04f);
                    }
                    if(!ui.Admin)LibraryButton(c,ui,"SAVE NEW VERSION","version "+selected.Id,.715f,.285f,.25f,.045f,false,true);
                }
                else LibraryLabel(c,"Save a finished tattoo to begin your collection.",.385f,.70f,.58f,.07f,14);
                LibraryLabel(c,"03   RECOVERY",.385f,.225f,.58f,.035f,15);
                bool auto=File.Exists(LibraryPath(ui.Target,"recovery.bin")),undo=File.Exists(LibraryPath(ui.Target,"undo.bin"));
                LibraryLabel(c,"Auto-save: "+(auto?"Available":"None")+"   Undo: "+(undo?"Available":"None"),.385f,.185f,.31f,.035f,11);
                if(auto)LibraryButton(c,ui,"VIEW AUTO-SAVE","snapshotpreview recovery",.705f,.185f,.13f,.035f);
                if(undo)LibraryButton(c,ui,"VIEW UNDO","snapshotpreview undo",.84f,.185f,.125f,.035f);
                if(ui.Admin)
                {
                    LibraryButton(c,ui,"QUARANTINE","lock",.035f,.14f,.32f,.045f,true);
                    LibraryButton(c,ui,"RELEASE (APPROVE SAVES)","release",.035f,.085f,.32f,.045f,true);
                    LibraryButton(c,ui,"PURGE ALL PERSONAL SAVES","purge",.385f,.13f,.58f,.045f,true);
                }
                else
                {
                    if(auto)LibraryButton(c,ui,"RESTORE AUTO-SAVE","restore",.385f,.13f,.28f,.045f,false,true);
                    if(undo)LibraryButton(c,ui,"UNDO LAST APPLY","undo",.685f,.13f,.28f,.045f);
                    if(PersonalPermission(p))LibraryButton(c,ui,"CREATIVE STUDIO","studio",.385f,.075f,.28f,.045f);
                    if(settings.EnableNative3D&&NativePermission(p))LibraryButton(c,ui,"NATIVE EDITOR","native",.685f,.075f,.28f,.045f);
                }
                if(ui.Confirm!=""&&Time.realtimeSinceStartup<=ui.ConfirmUntil)
                {
                    LibraryLabel(c,ui.Confirm=="release"?"Approve ALL retained saves?":"Confirm: "+ui.Confirm.Split(' ')[0]+"?",.035f,.035f,.32f,.035f,13);
                    LibraryButton(c,ui,"CONFIRM","confirm",.385f,.025f,.18f,.04f,true);
                    LibraryButton(c,ui,"CANCEL","dismiss",.575f,.025f,.18f,.04f);
                }
                else {ui.Confirm="";LibraryLabel(c,ui.Message,.035f,.025f,.78f,.04f,12);}
            }
            catch(Exception ex){LibraryLabel(c,"Library read failed: "+ex.GetBaseException().Message,.035f,.70f,.93f,.10f,14);}
            LibraryLabel(c,"Made by Snus",.85f,.015f,.13f,.03f,12);
            CuiHelper.DestroyUi(p,LibraryRoot);SendUi(p,c);
        }
        private static bool LibraryDestructive(string op)
        {return op=="delete"||op=="deleteall"||op=="purge"||op=="release"||op=="lock"||op=="wear"||op=="restore"||op=="undo";}
        private string LibraryAction(BasePlayer p,ulong id,bool admin,string[] args)
        {
            if(args.Length==0)throw new InvalidDataException("Library command required.");
            string op=args[0],key=args.Length>1?args[1]:"";int number;
            if(admin)
            {
                if(!CanModerate(p))throw new InvalidOperationException("Moderation permission required.");
                if(op!="purge"&&op!="release"&&op!="lock"&&op!="deleteall"&&op!="delete")throw new InvalidDataException("Unknown library moderation command.");
                Audit(p,id,"library-"+op,"requested");
                string result;
                if(op=="purge"&&args.Length==1)result=PurgeLibrary(id);
                else if(op=="release"&&args.Length==1)result=ReleaseLibrary(id);
                else if(op=="lock"&&args.Length==1){QuarantineLibrary(id,true);result="Library quarantined.";}
                else if(op=="deleteall"&&args.Length==2){QuarantineLibrary(id,true);result=DeleteLibraryVersion(id,ReadLibrary(id),key,0);}
                else if(op=="delete"&&args.Length==3&&int.TryParse(args[2],out number)&&number>0){QuarantineLibrary(id,true);result=DeleteLibraryVersion(id,ReadLibrary(id),key,number);}
                else throw new InvalidDataException("Unknown library moderation command.");
                AuditResult(p,id,"library-"+op,"success");return result;
            }
            return QueueLibraryIo(p,id,args);
        }
        // Workers only read saved files and prepare unique staging files. All
        // canonical publication and Rust texture operations stay on main thread.
        private sealed class LibraryIo
        {
            public BasePlayer Player;
            public ulong Id;
            public string Op,Key,Temp;
            public uint Head,Body;
            public int Version,MaxDesigns,MaxVersions;
            public long Limit,Sequence,EnqueuedAt;
            public LibraryPair Captured;
            public Task<LibraryIoResult> Task;
            public volatile bool Cancelled;
        }
        private sealed class LibraryIoResult
        {
            public LibraryPair Pair;
            public LibrarySnapshot Snapshot;
            public string Message;
            public bool Publish;
        }
        private readonly Dictionary<ulong,LibraryIo> libraryIo=new Dictionary<ulong,LibraryIo>();
        private long libraryIoCompleted,libraryIoCancelled,libraryIoWorkerTicks,libraryIoPublishMax,librarySequence;
        private static void DeleteLibraryTemp(LibraryIo work)
        {
            if(work.Temp==null)return;
            try{File.Delete(work.Temp);}catch{}
        }
        private void CancelLibraryIo(ulong id)
        {
            LibraryIo work;if(!libraryIo.TryGetValue(id,out work))return;
            work.Cancelled=true;
            if(work.Task!=null&&work.Task.IsCompleted)DeleteLibraryTemp(work);
        }
        private string QueueLibraryIo(BasePlayer p,ulong id,string[] args)
        {
            if(p==null||id!=p.userID||!LibrarySafe(p))throw new InvalidOperationException("Library access denied or tattoo session busy.");
            if(libraryIo.ContainsKey(id))throw new InvalidOperationException("A library operation is still running.");
            if(libraryIo.Count>=settings.MaxPendingLibraryOperations){admissionRejected++;throw new InvalidOperationException("Library queue full. Try again shortly.");}
            float next;if(libraryActionCooldown.TryGetValue(id,out next)&&Time.realtimeSinceStartup<next)
                throw new InvalidOperationException("Wait one second between library operations.");
            string op=args[0],key=args.Length>1?args[1]:"";int number=0;
            if(op=="save"&&args.Length>=2){key=string.Join(" ",args,1,args.Length-1).Trim();if(!LibraryNameValid(key))throw new InvalidDataException("Name: 1-40 letters, numbers, spaces, hyphens or underscores.");}
            else if((op=="version"||op=="deleteall")&&args.Length==2){}
            else if((op=="wear"||op=="delete")&&args.Length==3&&int.TryParse(args[2],out number)&&number>0){}
            else if((op=="restore"||op=="undo"||op=="checkpoint")&&args.Length==1){}
            else throw new InvalidDataException("Use /tsil library for the tattoo library.");
            var work=new LibraryIo{Player=p,Id=id,Op=op,Key=key,Version=number,Head=p.tattooHeadCrc,Body=p.tattooBodyCrc,
                MaxDesigns=settings.MaxLibraryDesigns,MaxVersions=settings.MaxLibraryVersions,Limit=(long)settings.MaxLibraryMiB*1048576};
            if(op=="checkpoint"&&!settings.LibraryAutoSave)throw new InvalidOperationException("Auto-save is disabled.");
            if(op=="save"||op=="version"||op=="delete"||op=="deleteall")
                work.Temp=LibraryPath(id,"designs.bin."+Guid.NewGuid().ToString("N")+".stage");
            work.Sequence=++librarySequence;work.EnqueuedAt=Stopwatch.GetTimestamp();
            libraryActionCooldown[id]=Time.realtimeSinceStartup+1f;libraryIo.Add(id,work);RecordCapacity();WakePump(cooldownPump);WakePump(ioPump);
            return "Library operation queued.";
        }
        private void FinishQueuedLibraryFailure(LibraryIo work,string message)
        {
            libraryIo.Remove(work.Id);libraryIoCancelled++;DeleteLibraryTemp(work);
            var p=work.Player;if(p==null||!p.IsConnected)return;
            ChatReply(p,message);
            LibraryUi ui;if(libraryUis.TryGetValue(p.userID,out ui)&&!ui.Admin){ui.Message=message;DrawLibrary(ui);}
        }
        private void StartNextLibraryIo()
        {
            LibraryIo next=null;int running=0;
            foreach(var work in libraryIo.Values)
            {
                if(work.Task!=null){running++;continue;}
                if(next==null||work.Sequence<next.Sequence)next=work;
            }
            if(next==null)return;
            var p=next.Player;long age=Stopwatch.GetTimestamp()-next.EnqueuedAt;
            if(next.Cancelled||p==null||!p.IsConnected)
            {FinishQueuedLibraryFailure(next,"Library operation cancelled.");return;}
            if(age>settings.LibraryQueueTimeoutSeconds*(long)Stopwatch.Frequency)
            {libraryQueueExpired++;FinishQueuedLibraryFailure(next,"Library queue timed out. Try again.");return;}
            if(running>=4||Volatile.Read(ref workerCount)>=workerLimit)return;
            try
            {
                // Capture only when admitted, after checking the exact queued CRCs
                // and permissions. No queued texture arrays or staged disk files.
                if(!LibrarySafe(p)||p.userID!=next.Id||p.tattooHeadCrc!=next.Head||p.tattooBodyCrc!=next.Body)
                    throw new InvalidOperationException("Library operation cancelled: tattoo state, permissions or moderation changed.");
                if(next.Op=="save"||next.Op=="version"||next.Op=="checkpoint")
                {
                    next.Captured=CaptureLibraryPair(p);
                    if(next.Captured.EmptyPair)throw new InvalidDataException("There are no tattoos to save.");
                }
                if(next.Op=="checkpoint"&&!settings.LibraryAutoSave)throw new InvalidOperationException("Auto-save is disabled.");
                Interlocked.Increment(ref workerCount);
                try
                {
                    next.Task=Task.Run(()=>{
                        long start=Stopwatch.GetTimestamp();
                        try{return PrepareLibraryIo(next);}
                        finally{Interlocked.Add(ref libraryIoWorkerTicks,Stopwatch.GetTimestamp()-start);Interlocked.Decrement(ref workerCount);}
                    });
                }
                catch{Interlocked.Decrement(ref workerCount);throw;}
                next.Task.ContinueWith(task=>{if(task.IsFaulted){var ignored=task.Exception;}if(next.Cancelled||task.IsFaulted||task.IsCanceled)DeleteLibraryTemp(next);});
                libraryQueuedStarts++;libraryQueueWaitMax=Math.Max(libraryQueueWaitMax,age);
                double ms=age*1000.0/Stopwatch.Frequency;
                libraryWaitBuckets[ms<100?0:ms<500?1:ms<1000?2:ms<5000?3:4]++;
            }
            catch(Exception ex){FinishQueuedLibraryFailure(next,ex.GetBaseException().Message);}
        }
        private LibraryIoResult PrepareLibraryIo(LibraryIo work)
        {
            if(work.Cancelled)return null;
            string op=work.Op;
            if(op=="restore"||op=="undo")return new LibraryIoResult{Snapshot=ReadLibrarySnapshotRaw(work.Id,op=="undo"?"undo.bin":"recovery.bin")};
            if(op=="checkpoint")return new LibraryIoResult{Pair=work.Captured};
            if(op=="wear")
            {
                var design=FindLibraryDesign(ReadLibrary(work.Id,true),work.Key);
                if(design==null)throw new InvalidDataException("Design not found.");
                return new LibraryIoResult{Pair=ReadLibraryPreviewPair(work.Id,design.Id,work.Version)};
            }
            var data=ReadLibrary(work.Id);
            string message;
            if(op=="save"||op=="version")
            {
                LibraryDesign d=null;
                if(op=="version")
                {d=FindLibraryDesign(data,work.Key);if(d==null)throw new InvalidDataException("Design not found.");}
                else foreach(var item in data.Designs)if(string.Equals(item.Name,work.Key,StringComparison.OrdinalIgnoreCase)){d=item;break;}
                if(d==null)
                {
                    if(data.Designs.Count>=work.MaxDesigns)throw new InvalidDataException("Design limit reached.");
                    d=new LibraryDesign{Id=Guid.NewGuid().ToString("N"),Name=work.Key};data.Designs.Add(d);
                }
                if(d.Versions.Count>=work.MaxVersions)throw new InvalidDataException("Version limit reached. Delete an older version.");
                if(d.Next==int.MaxValue)throw new InvalidDataException("Version number exhausted.");
                d.Versions.Add(new LibraryVersion{Number=d.Next++,Ticks=DateTime.UtcNow.Ticks,Pair=work.Captured});
                message=op=="save"?"Current tattoos saved.":"New version saved.";
            }
            else
            {
                var d=FindLibraryDesign(data,work.Key);if(d==null)throw new InvalidDataException("Design not found.");
                if(op=="deleteall")data.Designs.Remove(d);
                else
                {
                    var v=FindLibraryVersion(d,work.Version);if(v==null)throw new InvalidDataException("Version not found.");
                    d.Versions.Remove(v);if(d.Versions.Count==0)data.Designs.Remove(d);
                }
                message=op=="deleteall"?"Design deleted.":"Version deleted.";
            }
            if(work.Cancelled)return null;
            Directory.CreateDirectory(LibraryDir(work.Id));
            using(var stream=new FileStream(work.Temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {WriteLibraryStream(stream,data,op=="delete"||op=="deleteall"?LibraryHardBytes:work.Limit);stream.Flush(true);}
            return new LibraryIoResult{Publish=true,Message=message};
        }
        private void PollLibraryIo()
        {
            if(stopping)return;
            foreach(var work in Snapshot(ioScratch,libraryIo.Values))
            {
                if(work.Task==null||!work.Task.IsCompleted)continue;
                libraryIo.Remove(work.Id);
                var p=work.Player;string message;
                long start=Stopwatch.GetTimestamp();
                try
                {
                    if(work.Cancelled||!LibrarySafe(p)||p.userID!=work.Id||p.tattooHeadCrc!=work.Head||p.tattooBodyCrc!=work.Body)
                    {libraryIoCancelled++;throw new InvalidOperationException("Library operation cancelled: tattoo state, permissions or moderation changed.");}
                    var result=work.Task.GetAwaiter().GetResult();
                    if(result==null)throw new InvalidOperationException("Library operation cancelled.");
                    if(result.Publish)
                    {
                        string path=LibraryPath(work.Id,"designs.bin");
                        if(File.Exists(path))File.Replace(work.Temp,path,null);else File.Move(work.Temp,path);
                        InvalidateLibraryPreviews(work.Id);
                        if(work.Captured!=null)TrySaveRecovery(p,work.Captured);
                        message=result.Message;
                    }
                    else if(work.Op=="checkpoint")
                    {
                        if(!settings.LibraryAutoSave)throw new InvalidOperationException("Auto-save is disabled.");
                        CheckLibraryPair(result.Pair);
                        WriteLibraryPair(work.Id,"recovery.bin",result.Pair);
                        recoveryCrcs[work.Id]=((ulong)work.Head<<32)|work.Body;
                        message="Recovery checkpoint saved.";
                    }
                    else if(result.Snapshot!=null)
                    {
                        bool undo=work.Op=="undo";
                        if(undo&&(work.Head!=result.Snapshot.ExpectedH||work.Body!=result.Snapshot.ExpectedB))
                            throw new InvalidOperationException("Tattoo changed since library apply. Undo is no longer valid.");
                        message=WearLibraryPair(p,result.Snapshot.Pair,undo);
                    }
                    else message=WearLibraryPair(p,result.Pair);
                    libraryIoCompleted++;
                }
                catch(Exception ex){message=ex.GetBaseException().Message;}
                finally
                {
                    DeleteLibraryTemp(work);
                    long elapsed=Stopwatch.GetTimestamp()-start;libraryIoPublishMax=Math.Max(libraryIoPublishMax,elapsed);LibraryTiming(start);
                }
                if(p!=null&&p.IsConnected)
                {
                    ChatReply(p,message);
                    LibraryUi ui;if(libraryUis.TryGetValue(p.userID,out ui)&&!ui.Admin)
                    {ui.Message=message;if(work.Op=="save"&&message=="Current tattoos saved.")ui.Name="";DrawLibrary(ui);}
                }
                return; // one publication per poll
            }
            StartNextLibraryIo(); // FIFO start, at most one per poll.
        }
        [ConsoleCommand("tsa.library")]
        private void LibraryInput(ConsoleSystem.Arg arg)
        {
            var p=arg.Player();LibraryUi ui;
            if(p==null||!libraryUis.TryGetValue(p.userID,out ui)||ui.Token!=arg.GetString(0,""))return;
            if(ui.Admin?!CanModerate(p):!LibraryAllowed(p)){CloseLibrary(p);return;}
            ui.Last=Time.realtimeSinceStartup;string op=arg.GetString(1,""),key=arg.GetString(2,"");
            if(op=="close"){CloseLibrary(p);return;}
            if(Time.realtimeSinceStartup<ui.NextInput)return;ui.NextInput=Time.realtimeSinceStartup+.25f;
            if(ui.Preview!=null){LibraryPreviewInput(ui,op,key);return;}
            if(op=="moderation"&&ui.Admin){OpenModeration(p,ui.Target);return;}
            if(op=="preview")
            {
                int version;if(!int.TryParse(arg.GetString(3,""),out version)||version<=0)return;
                try{OpenLibraryPreview(ui,key,version);}
                catch(Exception ex){ui.Message=ex.GetBaseException().Message;DrawLibrary(ui);}
                return;
            }
            if(op=="snapshotpreview"&&(key=="recovery"||key=="undo"))
            {
                try{OpenLibraryPreview(ui,key,0);}
                catch(Exception ex){ui.Message=ex.GetBaseException().Message;DrawLibrary(ui);}
                return;
            }
            if(op=="studio"&&!ui.Admin&&PersonalPermission(p)){CloseLibrary(p);OpenEditor(p);return;}
            if(op=="native"&&!ui.Admin){StartNativeEditor(p,p,false);return;}
            if(op=="name"&&!ui.Admin)
            {
                var words=new List<string>();for(int i=2;i<(arg.Args?.Length??0);i++)words.Add(arg.GetString(i,""));
                string name=string.Join(" ",words.ToArray()).Trim();
                if(LibraryNameValid(name))ui.Name=name;else ui.Message="Invalid design name.";
                ui.Confirm="";DrawLibrary(ui);return;
            }
            if(op=="select"){ui.Selected=key;ui.VersionPage=0;ui.Confirm="";DrawLibrary(ui);return;}
            if(op=="prev"||op=="next"){ui.Page+=op=="prev"?-1:1;ui.Selected=null;ui.Confirm="";DrawLibrary(ui);return;}
            if(op=="vprev"||op=="vnext"){ui.VersionPage+=op=="vprev"?-1:1;ui.Confirm="";DrawLibrary(ui);return;}
            if(op=="dismiss"){ui.Confirm="";DrawLibrary(ui);return;}
            string[] args;
            if(op=="confirm")
            {
                if(ui.Confirm==""||Time.realtimeSinceStartup>ui.ConfirmUntil){ui.Confirm="";DrawLibrary(ui);return;}
                args=ui.Confirm.Split(' ');ui.Confirm="";
            }
            else
            {
                if(op=="save")args=new[]{"save",ui.Name};
                else if(op=="wear"||op=="delete")args=new[]{op,key,arg.GetString(3,"")};
                else if(op=="deleteall"||op=="version")args=new[]{op,key};
                else if(op=="restore"||op=="undo"||op=="checkpoint"||op=="purge"||op=="release"||op=="lock")args=new[]{op};
                else return;
                if(LibraryDestructive(op)){ui.Confirm=string.Join(" ",args);ui.ConfirmUntil=Time.realtimeSinceStartup+30f;DrawLibrary(ui);return;}
                ui.Confirm="";
            }
            long started=Stopwatch.GetTimestamp();
            try{ui.Message=LibraryAction(p,ui.Target,ui.Admin,args);}
            catch(Exception ex){ui.Message=ex.GetBaseException().Message;}
            finally{LibraryTiming(started);}
            DrawLibrary(ui);
        }
        private string LibraryList(ulong id)
        {
            var data=ReadLibrary(id,true);var text=new System.Text.StringBuilder("Tattoo library: "+id+(LibraryLocked(id)?" [UNDER REVIEW]":""));
            foreach(var d in data.Designs)
            {
                text.Append("\n").Append(d.Name).Append(" [").Append(d.Id).Append("]:");
                foreach(var v in d.Versions)text.Append(" v").Append(v.Number);
            }
            text.Append("\nAuto-save: ").Append(File.Exists(LibraryPath(id,"recovery.bin"))).Append(" | Undo: ").Append(File.Exists(LibraryPath(id,"undo.bin")));
            return text.ToString();
        }
        private void HandleLibrary(BasePlayer p,string[] args)
        {
            if(!LibraryAllowed(p)){if(p!=null)ChatReply(p,LibraryLocked(p.userID)?"Your tattoo library is under review or unavailable.":"Library access requires "+LibraryPerm+" and enabled library mode.");return;}
            if(args.Length==0||args[0]=="gui"){OpenLibrary(p);return;}
            long start=Stopwatch.GetTimestamp();
            try
            {
                if(args[0]=="list"&&args.Length==1)ChatReply(p,LibraryList(p.userID));
                else if(args[0]=="help")ChatReply(p,"/tsil library | /tsil library save <name> | /tsil library list | /tsil library wear <design-id> <version> | /tsil library restore | /tsil library undo | /tsil library checkpoint");
                else if(args[0]=="save"||args[0]=="wear"||args[0]=="restore"||args[0]=="undo"||args[0]=="checkpoint")ChatReply(p,LibraryAction(p,p.userID,false,args));
                else ChatReply(p,"Use /tsil library help or the library GUI.");
                LibraryUi ui;if(libraryUis.TryGetValue(p.userID,out ui)&&!ui.Admin)DrawLibrary(ui);
            }
            catch(Exception ex){ChatReply(p,"Library: "+ex.GetBaseException().Message);}
            finally{LibraryTiming(start);}
        }
        private void HandleLibraryAdmin(BasePlayer actor,string[] args)
        {
            if(!CanModerate(actor))return;
            if(args.Length<2){AdminReply(actor,"library <player|SteamID64> [list|lock|release|purge|delete <design-id> <version>|deleteall <design-id>]");return;}
            ulong id;string error;
            if(!SteamId(args[1],out id))
            {var target=ResolveModerationPlayer(args[1],out error);if(target==null){AdminReply(actor,error);return;}id=target.userID;}
            if(args.Length==2&&!ReferenceEquals(actor,null)){OpenLibrary(actor,id,true);return;}
            long start=Stopwatch.GetTimestamp();
            try
            {
                if(args.Length==2||args.Length==3&&args[2]=="list")AdminReply(actor,LibraryList(id));
                else{var action=new string[args.Length-2];Array.Copy(args,2,action,0,action.Length);AdminReply(actor,LibraryAction(actor,id,true,action));}
            }
            catch(Exception ex){AdminReply(actor,"Library moderation failed: "+ex.GetBaseException().Message);}
            finally{LibraryTiming(start);}
        }


        // Read-only library inspection. Never apply the selected pair to a player.
        private sealed class LibraryPreview
        {
            public string Design,Name,Gender="male",Side="front",Message="Loading saved textures...";
            public int Version;
            public bool Stale,Failed,CensorInverted;
            public int Zoom=100,Pan=50;
            public int CropW {get{return Math.Max(1,VW*100/Zoom);}}
            public int CropH {get{return Math.Max(1,VH*100/Zoom);}}
            public int CropX {get{return (VW-CropW)/2;}}
            public int CropY {get{return SliderNumber(Pan/100f,0,VH-CropH);}}
            public string CameraKey {get{return Key+":"+Zoom+":"+Pan;}}
            public float Deadline;
            public Task<LibraryPair> Read;
            public Task<PreviewDecodedPair> Decode;
            public bool DecodeAttempted;
            public LibraryPair Pair;
            public Color32[] Head,Body;
            public Task<byte[]> Render;
            public Job Cancel;
            public string RenderKey;
            public NetworkableId Entity;
            public uint Crc;
            public string Key {get{return Gender+"-"+Side;}}
        }
        private long libraryPreviewReads,libraryPreviewRenders,libraryPreviewDecodeTicks,libraryPreviewDecodeMax,libraryPreviewWorkerTicks;
        private sealed class LibraryCachedPreview
        {
            public ulong Owner;
            public byte[] Png;
            public long Used;
        }
        private readonly Dictionary<string,LibraryCachedPreview> libraryPreviewCache=new Dictionary<string,LibraryCachedPreview>();
        private long libraryCacheBytes,libraryCacheClock,libraryCacheHits,libraryCacheMisses;
        private bool LibraryPreviewAllowed(LibraryUi ui)
        {return ui!=null&&ui.Actor!=null&&ui.Actor.IsConnected&&(ui.Admin?CanModerate(ui.Actor):ui.Target==ui.Actor.userID&&LibraryAllowed(ui.Actor));}
        private string LibraryCacheKey(LibraryUi ui,LibraryPreview v)
        {return ui.Target.ToString(CultureInfo.InvariantCulture)+":"+v.Design+":"+v.Version+":"+v.CameraKey;}
        private void CacheLibraryPreview(LibraryUi ui,LibraryPreview v,byte[] bytes)
        {
            long cap=(long)settings.LibraryPreviewCacheMiB*1048576;
            if(cap==0||bytes.Length>cap)return;
            string key=LibraryCacheKey(ui,v);
            LibraryCachedPreview old;
            if(libraryPreviewCache.TryGetValue(key,out old)){libraryCacheBytes-=old.Png.Length;libraryPreviewCache.Remove(key);}
            while(libraryPreviewCache.Count>=64||libraryCacheBytes+bytes.Length>cap)
            {
                string oldest=null;long stamp=long.MaxValue;
                foreach(var entry in libraryPreviewCache)if(entry.Value.Used<stamp){stamp=entry.Value.Used;oldest=entry.Key;}
                if(oldest==null)break;
                libraryCacheBytes-=libraryPreviewCache[oldest].Png.Length;libraryPreviewCache.Remove(oldest);
            }
            libraryPreviewCache[key]=new LibraryCachedPreview{Owner=ui.Target,Png=bytes,Used=++libraryCacheClock};libraryCacheBytes+=bytes.Length;
        }
        private void InvalidateLibraryPreviews(ulong id)
        {
            CancelLibraryIo(id);
            foreach(var entry in new List<KeyValuePair<string,LibraryCachedPreview>>(libraryPreviewCache))
                if(entry.Value.Owner==id){libraryCacheBytes-=entry.Value.Png.Length;libraryPreviewCache.Remove(entry.Key);}
            foreach(var ui in libraryUis.Values)
                if(ui.Target==id&&ui.Preview!=null){ui.Preview.Stale=true;if(ui.Preview.Cancel!=null)ui.Preview.Cancel.Cancelled=true;WakePump(libraryPreviewPump);}
        }
        private void ReleaseLibraryPreviewImage(LibraryPreview v)
        {
            if(v.Crc==0)return;
            try
            {
                if(FileStorage.server!=null&&FileStorage.server.GetCrc(v.Entity,(ulong)v.Crc)==v.Crc)
                    FileStorage.server.Remove(v.Entity,(ulong)v.Crc);
            }
            catch(Exception ex){PrintWarning("Library preview cleanup: "+ex.Message);}
            finally{v.Crc=0;}
        }
        private void CloseLibraryPreview(LibraryUi ui)
        {
            var v=ui.Preview;if(v==null)return;
            ui.Preview=null;activeLibraryPreviews.Remove(ui);if(v.Cancel!=null)v.Cancel.Cancelled=true;
            ReleaseLibraryPreviewImage(v);
            v.Head=null;v.Body=null;v.Pair=null;v.Decode=null;
        }
        private void OpenLibraryPreview(LibraryUi ui,string design,int version)
        {
            if(!LibraryPreviewAllowed(ui)||!libraryReady)return;
            // Re-resolve the selection on the server; never accept file paths or texture bytes from the client.
            string name;
            if(version==0&&(design=="recovery"||design=="undo"))
            {
                if(!File.Exists(LibraryPath(ui.Target,design+".bin")))throw new InvalidDataException("Snapshot no longer exists.");
                name=design=="recovery"?"Auto-save":"Undo snapshot";
            }
            else
            {
                var d=FindLibraryDesign(ReadLibrary(ui.Target,true),design);
                if(FindLibraryVersion(d,version)==null)throw new InvalidDataException("Saved version no longer exists.");
                design=d.Id;name=d.Name;
            }
            int count=activeLibraryPreviews.Count-(ui.Preview==null?0:1);
            if(count>=Math.Min(settings.MaxLibraryPreviews,settings.MaxOpenEditors)){admissionRejected++;throw new InvalidOperationException("Too many active library inspections. Close another preview first.");}
            if(!ReserveSessions(editors.Count,count+1))throw new InvalidOperationException("Server session reservation limit reached.");
            CloseLibraryPreview(ui);ui.Confirm="";
            ui.Preview=new LibraryPreview{Design=design,Name=name,Version=version,Gender=LibraryMannequinGender(ui),Side=DefaultModelView(),Deadline=Time.realtimeSinceStartup+30f};activeLibraryPreviews.Add(ui);RecordCapacity();WakePump(libraryPreviewPump);
            DrawLibraryPreview(ui);
        }
        // Scan the texture table without loading unrelated texture bytes. Read from
        // one open file handle, so atomic replacement cannot mix two revisions.
        private LibraryPair ReadLibraryPreviewPair(ulong id,string design,int version)
        {
            string path=LibraryPath(id,"designs.bin");
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var r=new BinaryReader(fs))
            {
                if(fs.Length>LibraryHardBytes||r.ReadInt32()!=LibraryMagic||r.ReadInt32()!=1)throw new InvalidDataException("Unknown or oversized library.");
                int count=r.ReadInt32();
                if(count<0||count>2000)throw new InvalidDataException("Invalid texture table.");
                var offsets=new long[count];var sizes=new int[count];
                for(int i=0;i<count;i++)
                {
                    offsets[i]=fs.Position;
                    int n=r.ReadInt32();r.ReadUInt32();
                    if(n<0||n>NativeLimit(1)||n>fs.Length-fs.Position)throw new InvalidDataException("Invalid texture table length.");
                    sizes[i]=n;fs.Seek(n,SeekOrigin.Current);
                }
                int designs=r.ReadInt32();if(designs<0||designs>50)throw new InvalidDataException("Invalid design count.");
                int selectedH=-1,selectedB=-1;
                var ids=new HashSet<string>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<designs;i++)
                {
                    string key=new Guid(ReadLibraryBytes(r,16)).ToString("N"),name=r.ReadString();
                    int next=r.ReadInt32(),versions=r.ReadInt32();
                    if(!LibraryNameValid(name)||!names.Add(name)||!ids.Add(key)||next<2||versions<1||versions>20)
                        throw new InvalidDataException("Invalid design metadata.");
                    int last=0;
                    for(int j=0;j<versions;j++)
                    {
                        int number=r.ReadInt32();long ticks=r.ReadInt64();int h=r.ReadInt32(),b=r.ReadInt32();
                        if(number<=last||number>=next||ticks<DateTime.MinValue.Ticks||ticks>DateTime.MaxValue.Ticks
                            ||h<0||h>=count||b<0||b>=count||sizes[h]>NativeLimit(0))
                            throw new InvalidDataException("Invalid version metadata.");
                        if(key==design&&number==version){selectedH=h;selectedB=b;}
                        last=number;
                    }
                }
                if(fs.Position!=fs.Length||selectedH<0||selectedB<0)throw new InvalidDataException("Saved version missing or invalid.");
                fs.Position=offsets[selectedH];var head=ReadLibraryTexture(r,NativeLimit(0));
                fs.Position=offsets[selectedB];var body=ReadLibraryTexture(r,NativeLimit(1));
                return new LibraryPair{Head=head,Body=body};
            }
        }
        private Color32[] DecodeLibraryPreviewTexture(byte[] raw,int region)
        {
            int w=WidthFor(region),h=HeightFor(region);
            if(raw.Length==0)
            {
                if(region==0){if(blankHead==null)blankHead=new Color32[VHead];return blankHead;}
                if(blankBody==null)blankBody=new Color32[VBody];return blankBody;
            }
            if(!ValidAdminTexture(raw,region))throw new InvalidDataException("Invalid native texture.");
            Texture2D t=null;
            try
            {
                t=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if(!t.LoadImage(raw,false)||t.width!=w||t.height!=h)throw new InvalidDataException("Saved texture is not native-sized.");
                return t.GetPixels32();
            }
            finally{if(t!=null)UnityEngine.Object.Destroy(t);}
        }
        private void StoreLibraryPreview(LibraryPreview v,byte[] bytes)
        {
            if(CommunityEntity.ServerInstance==null||CommunityEntity.ServerInstance.net==null||FileStorage.server==null)
                throw new InvalidOperationException("CUI image storage unavailable.");
            // Session-specific ancillary metadata prevents sharing ownership of
            // a CRC slot with Creative Studio or another library preview.
            var entity=CommunityEntity.ServerInstance.net.ID;
            for(int attempt=0;attempt<4;attempt++)
            {
                byte[] unique;
                using(var output=new MemoryStream())
                {
                    output.Write(bytes,0,bytes.Length-12);
                    PngChunk(output,"tEXt",System.Text.Encoding.ASCII.GetBytes("TSA Preview\0"+Guid.NewGuid().ToString("N")));
                    output.Write(bytes,bytes.Length-12,12);unique=output.ToArray();
                }
                uint crc=FileStorage.ComputeCrc(unique);
                if(crc==0||FileStorage.server.GetCrc(entity,(ulong)crc)!=0)continue;
                FileStorage.server.StoreByCrc(entity,FileStorage.Type.png,unique);
                v.Entity=entity;v.Crc=crc;return;
            }
            throw new InvalidOperationException("Could not allocate an isolated preview slot.");
        }
        private void FailLibraryPreview(LibraryUi ui,string error)
        {
            var v=ui.Preview;if(v==null)return;
            v.Failed=true;if(v.Cancel!=null)v.Cancel.Cancelled=true;
            ReleaseLibraryPreviewImage(v);v.Head=null;v.Body=null;v.Pair=null;v.Decode=null;v.Read=null;v.Render=null;
            v.Message="Preview unavailable: "+error;DrawLibraryPreview(ui);
        }
        private void PollLibraryPreviews()
        {
            if(stopping)return;
            foreach(var ui in FairSnapshot(previewScratch,activeLibraryPreviews,ref inspectCursor))
            {
                var v=ui.Preview;if(v==null||v.Failed||v.Crc!=0)continue;
                if(ui.Actor==null){CloseLibraryPreview(ui);continue;}
                if(!LibraryPreviewAllowed(ui)){CloseLibrary(ui.Actor);continue;}
                if(v.Stale)
                {
                    CloseLibraryPreview(ui);ui.Message="Saved library changed. Select a version again.";DrawLibrary(ui);continue;
                }
                if(v.Failed)continue;
                try
                {
                    if(v.Crc!=0)continue;
                    if(Time.realtimeSinceStartup>v.Deadline)throw new TimeoutException("Preview timed out. Go back and reopen.");
                    if(v.Read!=null)
                    {
                        if(!v.Read.IsCompleted)continue;
                        v.Pair=v.Read.GetAwaiter().GetResult();v.Read=null;v.DecodeAttempted=false;libraryPreviewReads++;
                        break; // Read publication is its own stage.
                    }
                    if(v.Decode!=null)
                    {
                        if(!v.Decode.IsCompleted)continue;
                        var decoded=v.Decode.GetAwaiter().GetResult();v.Decode=null;
                        v.Head=decoded.Head;v.Body=decoded.Body;v.DecodeAttempted=true;
                        if(v.Pair.Head.Length==0)RememberPreviewRegion(null,0,0,v.Head);
                        if(v.Pair.Body.Length==0)RememberPreviewRegion(null,0,1,v.Body);
                        if(v.Head!=null&&v.Body!=null)v.Pair=null;
                        break;
                    }
                    if(v.Render!=null)
                    {
                        if(!v.Render.IsCompleted)continue;
                        var task=v.Render;bool valid=!v.Cancel.Cancelled&&v.RenderKey==v.CameraKey;
                        v.Render=null;v.Cancel=null;
                        if(valid)
                        {
                            byte[] bytes=task.GetAwaiter().GetResult();if(bytes==null)throw new InvalidDataException("Preview cancelled.");
                            CacheLibraryPreview(ui,v,bytes);StoreLibraryPreview(v,bytes);libraryPreviewRenders++;v.Message="Read-only saved version. No tattoos applied.";DrawLibraryPreview(ui);break;
                        }
                        // Faults of obsolete tasks are observed by the continuation.
                    }
                    LibraryCachedPreview cached;
                    if(v.Read==null&&v.Render==null&&libraryPreviewCache.TryGetValue(LibraryCacheKey(ui,v),out cached))
                    {
                        cached.Used=++libraryCacheClock;libraryCacheHits++;
                        StoreLibraryPreview(v,cached.Png);v.Message="Cached read-only preview. No tattoos applied.";DrawLibraryPreview(ui);break;
                    }
                    if(Volatile.Read(ref workerCount)>=workerLimit)continue;
                    if(v.Pair==null&&v.Head==null&&v.Body==null)
                    {
                        ulong target=ui.Target;string design=v.Design;int version=v.Version;
                        Interlocked.Increment(ref workerCount);
                        try
                        {
                            v.Read=Task.Run(()=>{
                                long tick=Stopwatch.GetTimestamp();
                                try{return version==0?ReadLibrarySnapshotRaw(target,design+".bin").Pair:ReadLibraryPreviewPair(target,design,version);}
                                finally{Interlocked.Add(ref libraryPreviewWorkerTicks,Stopwatch.GetTimestamp()-tick);Interlocked.Decrement(ref workerCount);}
                            });
                        }
                        catch{Interlocked.Decrement(ref workerCount);throw;}
                        v.Read.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                        break;
                    }
                    VisualMap map;string error;
                    if(!TryAcquireVisualMap(v.Key,out map,out error))
                    {
                        if(error!=null)throw new InvalidDataException(error);
                        continue;
                    }
                    if(v.Head==null||v.Body==null)
                    {
                        if(!v.DecodeAttempted)
                        {
                            var pair=v.Pair;var headCached=v.Head??(pair.Head.Length==0?blankHead:null);var bodyCached=v.Body??(pair.Body.Length==0?blankBody:null);bool enabled=settings.EnableManagedPreviewPng;
                            Interlocked.Increment(ref workerCount);
                            try{v.Decode=Task.Run(()=>{long tick=Stopwatch.GetTimestamp();try{return DecodePreviewPair(pair.Head,pair.Body,headCached,bodyCached,enabled);}finally{Interlocked.Add(ref libraryPreviewWorkerTicks,Stopwatch.GetTimestamp()-tick);Interlocked.Decrement(ref workerCount);}});}
                            catch{Interlocked.Decrement(ref workerCount);throw;}
                            v.Decode.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);break;
                        }
                        long tick=Stopwatch.GetTimestamp();
                        try
                        {
                            if(v.Head==null)v.Head=DecodeLibraryPreviewTexture(v.Pair.Head,0);
                            else if(v.Body==null)v.Body=DecodeLibraryPreviewTexture(v.Pair.Body,1);
                            if(v.Head!=null&&v.Body!=null)v.Pair=null;
                        }
                        finally{long elapsed=Stopwatch.GetTimestamp()-tick;libraryPreviewDecodeTicks+=elapsed;libraryPreviewDecodeMax=Math.Max(libraryPreviewDecodeMax,elapsed);RecordLatency(libraryFallbackLatency,elapsed);}
                        break; // At most one native texture decode per polling interval.
                    }
                    libraryCacheMisses++;var head=v.Head;var body=v.Body;var cancel=new Job();
                    int cropX=v.CropX,cropY=v.CropY,cropW=v.CropW,cropH=v.CropH;
                    v.Cancel=cancel;v.RenderKey=v.CameraKey;Interlocked.Increment(ref workerCount);
                    try
                    {
                        v.Render=Task.Run(()=>{
                            long tick=Stopwatch.GetTimestamp();
                            try
                            {
                                if(cancel.Cancelled)return null;
                                var image=MakeBodyPreview(map,head,body);
                                return cancel.Cancelled?null:EncodeManagedPng(CropPreview(image,cropX,cropY,cropW,cropH),cropW,cropH,cancel);
                            }
                            finally{Interlocked.Add(ref libraryPreviewWorkerTicks,Stopwatch.GetTimestamp()-tick);Interlocked.Decrement(ref workerCount);}
                        });
                    }
                    catch{v.Cancel=null;Interlocked.Decrement(ref workerCount);throw;}
                    v.Render.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                    break;
                }
                catch(Exception ex){FailLibraryPreview(ui,ex.GetBaseException().Message);}
            }
        }
        private void DrawLibraryPreview(LibraryUi ui)
        {
            if(!LibraryPreviewAllowed(ui)){CloseLibrary(ui.Actor);return;}
            var p=ui.Actor;var v=ui.Preview;if(v==null)return;
            ui.Token=Guid.NewGuid().ToString("N");
            var c=new CuiElementContainer();
            c.Add(new CuiPanel{Image={Color=UiBackground},RectTransform={AnchorMin="0.07 0.07",AnchorMax="0.93 0.93"},CursorEnabled=true,KeyboardEnabled=true},"Overlay",LibraryRoot);
            ThemeBackdrop(c,LibraryRoot,.07f,.07f,.93f,.93f);
            ThemeHeader(c,LibraryRoot,.914f);
            ThemePanel(c,LibraryRoot,LibraryRoot+".Theme.Summary",.020f,.857f,.980f,.905f,UiHeader);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Views",.020f,.100f,.290f,.855f);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Model",.300f,.100f,.700f,.855f);
            ThemeCard(c,LibraryRoot,LibraryRoot+".Theme.Inspection",.715f,.100f,.980f,.855f);
            LibraryLabel(c,ThemeTitle(ui.Admin?"SAVED DESIGN INSPECTION":"DESIGN PREVIEW"),.035f,.925f,.78f,.05f,20);
            LibraryButton(c,ui,"CLOSE","close",.86f,.925f,.105f,.045f);
            LibraryLabel(c,(ui.Admin?"TARGET: "+ui.Target+"   |   ":"")+v.Name+(v.Version==0?"":" / v"+v.Version),.035f,.87f,.92f,.04f,15);
            LibraryButton(c,ui,"BACK TO LIBRARY","previewback",.035f,.79f,.24f,.05f);
            LibraryLabel(c,"01   BODY MODEL",.035f,.71f,.24f,.04f,15);
            LibraryButton(c,ui,"MALE","previewgender male",.035f,.65f,.115f,.05f,false,v.Gender=="male");
            LibraryButton(c,ui,"FEMALE","previewgender female",.16f,.65f,.115f,.05f,false,v.Gender=="female");
            LibraryLabel(c,"02   CAMERA",.035f,.56f,.24f,.04f,15);
            bool orbit=IsOrbitView(v.Side);int angle=ViewAngle(v.Side);var angles=orbit?OrbitAngles:LegacyAngles;
            string slider="TSA.Slider.Library."+ui.Token+".";
            if(Math.Abs(ViewPitch(v.Side))==90)LibraryLabel(c,"POLE VIEW / ADJUST PITCH",.35f,.13f,.30f,.045f,12);
            else{LibraryLabel(c,"YAW / "+angle+"°",.35f,.166f,.30f,.027f,12);SliderTrack(c,LibraryRoot,slider+"yaw",.35f,.13f,.30f,.03f,angle/(float)angles[angles.Length-1]);}
            LibraryLabel(c,"ZOOM",.305f,.742f,.052f,.028f,10);
            VerticalSliderTrack(c,LibraryRoot,slider+"zoom",.325f,.29f,.018f,.44f,Math.Max(0,Array.IndexOf(SliderZooms,v.Zoom))/3f);
            LibraryLabel(c,v.Zoom+"%",.305f,.25f,.052f,.028f,10);
            LibraryLabel(c,"PAN",.63f,.742f,.04f,.028f,10);
            VerticalSliderTrack(c,LibraryRoot,slider+"pan",.64f,.29f,.017f,.44f,PanFraction(v.CropY,v.CropH));
            if(orbit){LibraryLabel(c,"PITCH",.665f,.742f,.04f,.028f,10);VerticalSliderTrack(c,LibraryRoot,slider+"pitch",.68f,.29f,.017f,.44f,(ViewPitch(v.Side)+90)/180f);LibraryLabel(c,ViewPitch(v.Side)+"°",.665f,.25f,.04f,.028f,10);}
            LibraryButton(c,ui,"RESET VIEW","previewreset",.035f,.48f,.24f,.045f);
            if(settings.EnablePreviewCensorship)LibraryButton(c,ui,ShowCensor(v.CensorInverted)?"CENSOR ON":"CENSOR OFF","previewcensor",.035f,.42f,.24f,.045f,false,ShowCensor(v.CensorInverted));
            LibraryLabel(c,"03   INSPECTION",.73f,.79f,.23f,.04f,15);
            LibraryLabel(c,"Saved head and body textures",.73f,.64f,.235f,.05f,13);
            LibraryLabel(c,"Read-only mannequin preview.\nThe player's appearance is unchanged.",.73f,.50f,.235f,.12f,13);
            LibraryLabel(c,ui.Admin?"Back to Library to delete or review saved versions.":"Back to Library to wear or manage this design.",.73f,.35f,.235f,.12f,13);
            c.Add(new CuiPanel{Image={Color=UiBorder},RectTransform={AnchorMin="0.5 0.48",AnchorMax="0.5 0.48",OffsetMin="-137 -218",OffsetMax="137 218"}},LibraryRoot,"TSA.Library.Inspect.Frame");
            c.Add(new CuiPanel{Image={Color=UiCard},RectTransform={AnchorMin="0.5 0.48",AnchorMax="0.5 0.48",OffsetMin="-135 -216",OffsetMax="135 216"}},LibraryRoot,"TSA.Library.Inspect.Image");
            if(v.Crc!=0)c.Add(new CuiElement{Parent="TSA.Library.Inspect.Image",Components={new CuiRawImageComponent{Png=v.Crc.ToString(CultureInfo.InvariantCulture),Color="1 1 1 1"},new CuiRectTransformComponent{AnchorMin="0 0",AnchorMax="1 1"}}});
            else c.Add(new CuiLabel{Text={Text=v.Failed?"Preview unavailable":"Loading saved design...",FontSize=15,Align=TextAnchor.MiddleCenter,Color=UiMuted},RectTransform={AnchorMin="0 0",AnchorMax="1 1"}},"TSA.Library.Inspect.Image");
            if(v.Crc!=0&&ShowCensor(v.CensorInverted))AddMannequinCensor(c,"TSA.Library.Inspect.Image",v.Gender,v.Side,v.CropX,v.CropY,v.CropW,v.CropH);
            LibraryLabel(c,v.Message,.035f,.025f,.80f,.05f,13);
            LibraryLabel(c,"Made by Snus",.85f,.015f,.13f,.03f,12);
            CuiHelper.DestroyUi(p,LibraryRoot);SendUi(p,c);
        }
        private void LibraryPreviewInput(LibraryUi ui,string op,string key)
        {
            var v=ui.Preview;if(v==null||!LibraryPreviewAllowed(ui))return;
            if(op=="previewback"){CloseLibraryPreview(ui);DrawLibrary(ui);return;}
            if(op=="previewcensor"&&settings.EnablePreviewCensorship){v.CensorInverted=!v.CensorInverted;DrawLibraryPreview(ui);return;}
            if(v.Failed||v.Stale)return;
            int cameraValue;
            if(op=="previewreset"){v.Zoom=100;v.Pan=50;v.Side=DefaultModelView();}
            else if(op=="previewzoom"&&int.TryParse(key,out cameraValue)&&Array.IndexOf(SliderZooms,cameraValue)>=0){if(v.Zoom==cameraValue)return;v.Zoom=cameraValue;if(v.Zoom==100)v.Pan=50;}
            else if(op=="previewpan"&&int.TryParse(key,out cameraValue)&&cameraValue>=0&&cameraValue<=100){if(v.Pan==cameraValue||v.Zoom==100)return;v.Pan=cameraValue;}
            else if(op=="previewgender"&&(key=="male"||key=="female"))
            {if(v.Gender==key)return;v.Gender=key;}
            else if(op=="previewside"&&IsBareOrbit(key))
            {if(v.Side==key)return;v.Side=key;}
            else return;
            if(v.Cancel!=null)v.Cancel.Cancelled=true;
            ReleaseLibraryPreviewImage(v);v.Deadline=Time.realtimeSinceStartup+30f;v.Message="Loading selected body view...";WakePump(libraryPreviewPump);
            DrawLibraryPreview(ui);
        }

        private static uint Read32(byte[] b, int i) { return ((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3]; }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320U ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static uint Crc(byte[] data, int offset, int count)
        {
            uint crc = 0xffffffffU;
            int end = offset + count;
            for (int i = offset; i < end; i++) crc = CrcTable[(crc ^ data[i]) & 255] ^ (crc >> 8);
            return crc ^ 0xffffffffU;
        }

        private static void DisposeRequest(Job job)
        {
            UnityWebRequest req = job.Request;
            BoundedDownload handler = job.Handler;
            job.Request = null;
            job.Handler = null;
            bool attached = req != null && handler != null && req.downloadHandler == handler;
            if (req != null) { try { req.Dispose(); } catch { } }
            if (handler != null) { handler.ReleaseBuffer(); if (!attached) handler.Dispose(); }
        }

        private static void Cancel(Job job)
        {
            job.Cancelled = true;
            if (job.Request != null) try { job.Request.Abort(); } catch { }
        }

        private void OnPlayerDisconnected(BasePlayer p, string reason)
        {
            if (p == null) return;
            CloseModeration(p);CloseLibrary(p);CancelLibraryIo(p.userID);recoveryCrcs.Remove(p.userID);libraryActionCooldown.Remove(p.userID);
            foreach (var active in new List<Job>(jobs.Values)) if (active.Admin && active.Actor == p) Cancel(active);
            CloseTargetEditors(p);
            Job job;
            if (jobs.TryGetValue(p.userID, out job)) Cancel(job);
        }

        private void PruneCooldown()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var pair in Snapshot(cooldownScratch,cooldown))
                if (!jobs.ContainsKey(pair.Key) && now - pair.Value >= settings.CooldownSeconds) cooldown.Remove(pair.Key);
            foreach (var pair in Snapshot(libraryCooldownScratch,libraryActionCooldown))
                if (!libraryIo.ContainsKey(pair.Key) && now >= pair.Value) libraryActionCooldown.Remove(pair.Key);
        }

        private void Unload()
        {
            stopping = true;StopAllPumps();
            foreach(var ui in new List<LibraryUi>(libraryUis.Values)){if(ui.Actor!=null)CloseLibrary(ui.Actor);else CloseLibraryPreview(ui);}
            foreach(var work in libraryIo.Values){work.Cancelled=true;if(work.Task!=null&&work.Task.IsCompleted)DeleteLibraryTemp(work);}
            libraryIo.Clear();libraryPreviewCache.Clear();libraryCacheBytes=0;
            libraryUis.Clear();activeLibraryPreviews.Clear();budgetWait.Clear();recoveryCrcs.Clear();libraryActionCooldown.Clear();
            foreach(var session in new List<NativeSession>(nativeSessions.Values))
            {
                if(session.Remote)AuditResult(session.Actor,session.TargetId,"native-3d","plugin-unload close-requested");
                RequestNativeClose(session);
            }
            nativeSessions.Clear();
            foreach (var mod in new List<ModerationUi>(moderationUi.Values)) if (mod.Player != null) CloseModeration(mod.Player);
            moderationUi.Clear();
            foreach (var ed in new List<Editor>(editors.Values)) CloseEditorSession(ed);
            editors.Clear();pickerQueue.Clear();mapEpoch++;mapQueue.Clear();mapFailures.Clear();modelCache.Clear();blankHead=null;blankBody=null;
            foreach (Job job in new List<Job>(jobs.Values))
            {
                Cancel(job);
                if (job.Routine != null && ServerMgr.Instance != null) ServerMgr.Instance.StopCoroutine(job.Routine);
                DisposeRequest(job);
            }
            jobs.Clear();
            cooldown.Clear();
        }
    }
}

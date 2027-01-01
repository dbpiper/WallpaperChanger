using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WallpaperChanger
{
    internal sealed class TestActionRecord
    {
        public string Id;
        public string Name;
        public string Status;          // running | completed | failed
        public string ResultJson = "{}";
        public string ErrorCode;
        public string ErrorMessage;
        public string ErrorField;
        public string Target;
        public readonly ManualResetEventSlim Completed = new ManualResetEventSlim(false);
    }

    // Owns the hidden MainForm and serialises every UI action onto the form's
    // STA thread. Runs on the main thread (already [STAThread]) inside
    // Application.Run; HTTP calls marshal through BeginInvoke.
    internal sealed class TestSession
    {
        private readonly object gate = new object();
        private readonly ManualResetEventSlim shutdownEvent = new ManualResetEventSlim(false);
        private readonly ManualResetEventSlim runLoopExited = new ManualResetEventSlim(false);
        private readonly string dataDir;
        private readonly string fixturesDir;
        private readonly TestDryRun dryRun;
        private readonly TestState state = new TestState();

        private readonly object actionsLock = new object();
        private readonly Dictionary<string, TestActionRecord> actions =
            new Dictionary<string, TestActionRecord>(StringComparer.Ordinal);
        private readonly Queue<string> actionOrder = new Queue<string>();
        private int actionCounter;
        private TestActionRecord activeJob;

        private MainForm form;
        private TestHttpServer server;
        private bool uiAttached;
        private bool shutdownRequested;
        private int exitCode;
        private int uiManagedThreadId;

        public TestSession(string dataDir, string fixturesDir, TestDryRun dryRun)
        {
            this.dataDir = dataDir;
            this.fixturesDir = fixturesDir;
            this.dryRun = dryRun;
        }

        public bool UiAttached { get { return uiAttached; } }
        public string DataDir { get { return dataDir; } }
        public string FixturesDir { get { return fixturesDir; } }
        internal MainForm Form { get { return form; } }
        internal TestDryRun DryRun { get { return dryRun; } }

        public bool IsShuttingDown
        {
            get { lock (gate) return shutdownRequested; }
        }

        public int ExitCode
        {
            get { lock (gate) return exitCode; }
        }

        public void AttachServer(TestHttpServer s)
        {
            server = s;
        }

        // Must run on the STA UI thread before the server starts.
        public void AttachForm()
        {
            form = new MainForm(true);
            // Pin the Application UI thread identity to this thread before any
            // HTTP thread can post work.
            uiManagedThreadId = Thread.CurrentThread.ManagedThreadId;
            int uiId = Application.UiThreadId;
            if (uiId == 0) { /* property call has the side effect */ }
            if (!form.IsHandleCreated) form.CreateHandle();
            uiAttached = true;
        }

        public int RunLoop()
        {
            if (uiAttached)
            {
                try
                {
                    Application.Run(form);
                }
                finally
                {
                    runLoopExited.Set();
                }
            }
            else
            {
                shutdownEvent.Wait();
                runLoopExited.Set();
            }
            return ExitCode;
        }

        public bool WaitRunLoopExit(int timeoutMs)
        {
            return runLoopExited.Wait(timeoutMs);
        }

        public void RequestShutdown(int code)
        {
            bool first;
            lock (gate)
            {
                first = !shutdownRequested;
                if (first)
                {
                    shutdownRequested = true;
                    exitCode = code;
                }
            }
            if (!first) return;
            if (!uiAttached)
            {
                shutdownEvent.Set();
                return;
            }
            // New actions are refused from this point on. Let an in-flight
            // apply job settle for at most 2 seconds while the UI thread keeps
            // pumping (the observer needs the UI thread to clear activeJob).
            if (Thread.CurrentThread.ManagedThreadId != uiManagedThreadId)
            {
                long deadline = Environment.TickCount64 + 2000;
                while (HasActiveJob() && Environment.TickCount64 < deadline && !IsFormGone())
                {
                    Thread.Sleep(20);
                }
            }
            PostExitToUi();
        }

        private bool HasActiveJob()
        {
            lock (actionsLock) { return activeJob != null; }
        }

        private bool IsFormGone()
        {
            MainForm f = form;
            return f == null || f.IsDisposed || f.Disposing;
        }

        private void PostExitToUi()
        {
            MainForm f = form;
            if (f == null)
            {
                shutdownEvent.Set();
                return;
            }
            try
            {
                if (!f.IsDisposed && !f.Disposing)
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        try { Application.Exit(); }
                        catch { shutdownEvent.Set(); }
                    }));
                }
                else
                {
                    shutdownEvent.Set();
                }
            }
            catch
            {
                shutdownEvent.Set();
            }
        }

        // ---- UI thread marshalling ----------------------------------------

        internal void InvokeUi(Action action, int timeoutMs)
        {
            InvokeUi<object>(delegate { action(); return null; }, timeoutMs);
        }

        internal T InvokeUi<T>(Func<T> func, int timeoutMs)
        {
            MainForm f = form;
            if (!uiAttached || f == null)
                throw new InvalidOperationException("UI is not attached");
            if (f.IsDisposed || f.Disposing)
                throw new ObjectDisposedException("MainForm");
            T result = default(T);
            Exception error = null;
            ManualResetEventSlim done = new ManualResetEventSlim(false);
            f.BeginInvoke(new Action(delegate
            {
                try { result = func(); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            }));
            if (!done.Wait(timeoutMs))
                throw new TimeoutException("UI call timed out");
            if (error != null)
                throw new InvalidOperationException("UI call failed", error);
            return result;
        }

        // ---- state --------------------------------------------------------

        public string GetStateJson(long? sinceRevision, int waitMs)
        {
            StateSnapshot snap = InvokeUi(delegate { return state.Build(form, dryRun, dataDir); }, 10000);
            if (sinceRevision.HasValue && waitMs > 0)
            {
                long deadline = Environment.TickCount64 + waitMs;
                while (snap.Revision <= sinceRevision.Value
                    && Environment.TickCount64 < deadline && !IsShuttingDown)
                {
                    long remain = deadline - Environment.TickCount64;
                    if (remain <= 0) break;
                    Thread.Sleep((int)Math.Min(20, remain));
                    if (IsShuttingDown) break;
                    try
                    {
                        snap = InvokeUi(delegate { return state.Build(form, dryRun, dataDir); }, 10000);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
            return snap.Json;
        }

        // ---- actions ------------------------------------------------------

        internal sealed class ActionDispatch
        {
            public TestError Error;
            public TestActionOutcome Outcome;
            public TestActionRecord JobRecord;
            public TestActionRecord SyncRecord;
            public int BeforeAttempts;
            public List<string> BeforeHistory;
            public bool BeforeBusy;
        }

        private sealed class JobProbe
        {
            public bool Busy;
            public int Attempts;
            public TestDryRun.LastApply Last;
            public int HistoryCount;
        }

        public void HandleActionPost(JsonElement root, int waitMs, out int status, out string json)
        {
            status = 500;
            json = null;
            try
            {
                if (root.ValueKind != JsonValueKind.Object)
                {
                    status = 422;
                    json = ErrorJson(new TestError
                    {
                        HttpStatus = 422, Code = "invalid_argument",
                        Message = "request body must be a JSON object", Field = "body"
                    });
                    return;
                }
                JsonElement nameEl;
                if (!root.TryGetProperty("name", out nameEl) || nameEl.ValueKind != JsonValueKind.String)
                {
                    status = 422;
                    json = ErrorJson(new TestError
                    {
                        HttpStatus = 422, Code = "invalid_argument",
                        Message = "missing action name", Field = "name"
                    });
                    return;
                }
                string name = nameEl.GetString();
                if (string.IsNullOrWhiteSpace(name))
                {
                    status = 422;
                    json = ErrorJson(new TestError
                    {
                        HttpStatus = 422, Code = "invalid_argument",
                        Message = "action name is empty", Field = "name"
                    });
                    return;
                }
                JsonElement args = default(JsonElement);
                JsonElement argsRaw;
                if (root.TryGetProperty("args", out argsRaw))
                {
                    if (argsRaw.ValueKind == JsonValueKind.Object)
                    {
                        args = argsRaw.Clone();
                    }
                    else if (argsRaw.ValueKind != JsonValueKind.Null)
                    {
                        status = 422;
                        json = ErrorJson(new TestError
                        {
                            HttpStatus = 422, Code = "invalid_argument",
                            Message = "args must be a JSON object", Field = "args"
                        });
                        return;
                    }
                }

                ActionDispatch dispatch = new ActionDispatch();
                InvokeUi(delegate
                {
                    dispatch.BeforeBusy = form.Test_Busy;
                    TestActionOutcome outcome = TestActions.Execute(form, dryRun, name, args, dataDir, fixturesDir);
                    dispatch.Outcome = outcome;
                    if (!outcome.Ok)
                    {
                        dispatch.Error = outcome.Error;
                        return;
                    }
                    if (outcome.IsJob)
                    {
                        lock (actionsLock)
                        {
                            if (activeJob != null)
                            {
                                dispatch.Error = BusyError(activeJob.Id);
                                return;
                            }
                        }
                        if (form.Test_Busy)
                        {
                            string aid = null;
                            lock (actionsLock)
                            {
                                if (activeJob != null) aid = activeJob.Id;
                            }
                            dispatch.Error = BusyError(aid);
                            return;
                        }
                        TestActionRecord rec = CreateRecordLocked(name, "running",
                            outcome.ResultJson, outcome.JobTarget);
                        dispatch.JobRecord = rec;
                        dispatch.BeforeAttempts = dryRun.Attempts;
                        dispatch.BeforeHistory = form.Test_HistoryEntries;
                        lock (actionsLock) { activeJob = rec; }
                        // PerformClick drives the real Next/Prev button handler;
                        // the work itself runs on MainForm's worker task.
                        if (outcome.JobTarget == "rotation.auto") form.Test_AutoRotate();
                        else form.Test_Click(outcome.JobTarget);
                        return;
                    }
                    TestActionRecord syncRec = CreateRecordLocked(name, "completed",
                        outcome.ResultJson, null);
                    dispatch.SyncRecord = syncRec;
                }, 30000);

                if (dispatch.Error != null)
                {
                    status = dispatch.Error.HttpStatus;
                    json = ErrorJson(dispatch.Error);
                    return;
                }

                if (dispatch.JobRecord != null)
                {
                    TestActionRecord rec = dispatch.JobRecord;
                    StartJobObserver(rec, dispatch.BeforeAttempts);
                    if (waitMs > 0)
                    {
                        try { rec.Completed.Wait(waitMs); } catch { }
                    }
                    bool running;
                    lock (actionsLock) { running = rec.Status == "running"; }
                    status = running ? 202 : 200;
                    string stateJson = GetStateJson(null, 0);
                    json = BuildActionResponse(rec, stateJson);
                    return;
                }

                TestActionRecord sync = dispatch.SyncRecord;
                // A scene change starts a real wallpaper switch on a worker
                // thread. Sync actions return only after it settles so the
                // response state and any follow-up action see the result.
                if (!dispatch.BeforeBusy) WaitForWallpaperSwitch();
                status = 200;
                json = BuildActionResponse(sync, GetStateJson(null, 0));
            }
            catch (Exception ex)
            {
                try { Log.Write("test-action: internal error: " + ex.GetType().Name); } catch { }
                status = 500;
                json = ErrorJson(new TestError
                {
                    HttpStatus = 500, Code = "internal_error", Message = "internal error"
                });
            }
        }

        private void WaitForWallpaperSwitch()
        {
            long deadline = Environment.TickCount64 + 30000;
            while (Environment.TickCount64 < deadline && !IsShuttingDown)
            {
                bool busy;
                try { busy = InvokeUi(delegate { return form.Test_Busy; }, 5000); }
                catch { return; }
                if (!busy) return;
                Thread.Sleep(10);
            }
        }

        public void HandleActionGet(string id, out int status, out string json)
        {
            status = 404;
            json = null;
            try
            {
                TestActionRecord rec = null;
                lock (actionsLock)
                {
                    actions.TryGetValue(id, out rec);
                }
                if (rec == null)
                {
                    status = 404;
                    json = ErrorJson(new TestError
                    {
                        HttpStatus = 404, Code = "unknown_action_id",
                        Message = "unknown or expired action id"
                    });
                    return;
                }
                status = 200;
                json = BuildActionResponse(rec, GetStateJson(null, 0));
            }
            catch (Exception ex)
            {
                try { Log.Write("test-action: get failed: " + ex.GetType().Name); } catch { }
                status = 500;
                json = ErrorJson(new TestError
                {
                    HttpStatus = 500, Code = "internal_error", Message = "internal error"
                });
            }
        }

        private TestActionRecord CreateRecordLocked(string name, string status, string resultJson,
            string target)
        {
            lock (actionsLock)
            {
                actionCounter++;
                string id = "act-" + actionCounter.ToString("D6", CultureInfo.InvariantCulture);
                TestActionRecord rec = new TestActionRecord
                {
                    Id = id,
                    Name = name,
                    Status = status,
                    ResultJson = string.IsNullOrEmpty(resultJson) ? "{}" : resultJson,
                    Target = target
                };
                actions[id] = rec;
                actionOrder.Enqueue(id);
                while (actionOrder.Count > 64)
                {
                    string old = actionOrder.Dequeue();
                    actions.Remove(old);
                }
                return rec;
            }
        }

        private static TestError BusyError(string activeActionId)
        {
            return new TestError
            {
                HttpStatus = 409,
                Code = "busy",
                Message = "another action is already running",
                ActiveActionId = activeActionId
            };
        }

        private void StartJobObserver(TestActionRecord rec, int beforeAttempts)
        {
            Task.Run(delegate
            {
                try
                {
                    long deadline = Environment.TickCount64 + 120000;
                    while (!IsShuttingDown && Environment.TickCount64 < deadline)
                    {
                        JobProbe probe = null;
                        try
                        {
                            probe = InvokeUi(delegate
                            {
                                return new JobProbe
                                {
                                    Busy = form.Test_Busy,
                                    Attempts = dryRun.Attempts,
                                    Last = dryRun.Snapshot().Last,
                                    HistoryCount = form.Test_HistoryEntries.Count
                                };
                            }, 2000);
                        }
                        catch (ObjectDisposedException)
                        {
                            return;
                        }
                        catch (InvalidOperationException)
                        {
                            if (IsShuttingDown) return;
                            Thread.Sleep(20);
                            continue;
                        }
                        catch (TimeoutException)
                        {
                            if (IsShuttingDown) return;
                            Thread.Sleep(20);
                            continue;
                        }
                        if (probe != null && !probe.Busy)
                        {
                            FinishJob(rec, probe, beforeAttempts);
                            return;
                        }
                        Thread.Sleep(20);
                    }
                    if (!IsShuttingDown) FinishJobTimeout(rec);
                }
                catch
                {
                    try { rec.Completed.Set(); } catch { }
                }
            });
        }

        private void FinishJob(TestActionRecord rec, JobProbe probe, int beforeAttempts)
        {
            string status;
            string resultJson;
            string errCode = null;
            string errMsg = null;
            if (probe.Attempts > beforeAttempts && probe.Last != null)
            {
                if (probe.Last.Ok)
                {
                    status = "completed";
                    resultJson = JobResultJson(rec.Target, true, probe.Last.Path, probe.Last.Style);
                }
                else
                {
                    status = "failed";
                    errCode = "apply_failed";
                    errMsg = "dry-run apply failed";
                    resultJson = JobResultJson(rec.Target, false, probe.Last.Path, probe.Last.Style);
                }
            }
            else
            {
                status = "failed";
                errCode = "no_pictures";
                errMsg = "no picture available to apply";
                resultJson = JobResultJson(rec.Target, false, null, null);
            }
            lock (actionsLock)
            {
                rec.Status = status;
                rec.ResultJson = resultJson;
                rec.ErrorCode = errCode;
                rec.ErrorMessage = errMsg;
                if (ReferenceEquals(activeJob, rec)) activeJob = null;
            }
            rec.Completed.Set();
        }

        private void FinishJobTimeout(TestActionRecord rec)
        {
            lock (actionsLock)
            {
                if (rec.Status == "running")
                {
                    rec.Status = "failed";
                    rec.ErrorCode = "internal_error";
                    rec.ErrorMessage = "action timed out";
                }
                if (ReferenceEquals(activeJob, rec)) activeJob = null;
            }
            rec.Completed.Set();
        }

        private static string JobResultJson(string target, bool applied, string path, string style)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    if (target != null) w.WriteString("target", target);
                    w.WriteBoolean("applied", applied);
                    if (path != null) w.WriteString("path", path);
                    if (style != null) w.WriteString("style", style);
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string ErrorJson(TestError e)
        {
            return TestHttpServer.ErrorJson(e.Code, e.Message, e.Field, e.ActiveActionId);
        }

        private string BuildActionResponse(TestActionRecord rec, string stateJson)
        {
            string id, name, status, result, errCode, errMsg, errField;
            lock (actionsLock)
            {
                id = rec.Id;
                name = rec.Name;
                status = rec.Status;
                result = rec.ResultJson;
                errCode = rec.ErrorCode;
                errMsg = rec.ErrorMessage;
                errField = rec.ErrorField;
            }
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteBoolean("ok", true);
                    w.WriteStartObject("action");
                    w.WriteString("id", id);
                    w.WriteString("name", name);
                    w.WriteString("status", status);
                    if (errCode != null)
                    {
                        w.WriteStartObject("error");
                        w.WriteString("code", errCode);
                        w.WriteString("message", errMsg ?? "");
                        if (errField != null) w.WriteString("field", errField);
                        w.WriteEndObject();
                    }
                    else
                    {
                        w.WriteNull("error");
                    }
                    w.WritePropertyName("result");
                    w.WriteRawValue(string.IsNullOrEmpty(result) ? "{}" : result);
                    w.WriteEndObject();
                    w.WriteString("actionId", id);
                    w.WritePropertyName("state");
                    w.WriteRawValue(stateJson);
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public void DisposeSession()
        {
            uiAttached = false;
            MainForm f = form;
            form = null;
            if (f != null)
            {
                try
                {
                    if (!f.IsDisposed) f.Dispose();
                }
                catch { }
            }
            shutdownEvent.Set();
        }
    }
}

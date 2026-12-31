// Copyright (C) 2026 wynneceles. GPL v3. Compile with the production UpdateTree.
using System;
using System.IO;
using BootAnimationUpdate;

class UpdateTreeTests
{
    const string App = "Example";
    static int count;
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static void Refuses(Action f)
    {
        try { f(); } catch (IOException) { return; }
        throw new Exception("expected refusal");
    }

    static UpdateTree Reload(UpdateTree t) { return new UpdateTree(t.Work, App); }
    static void IsOld(UpdateTree t)
    {
        Check(File.ReadAllText(t.Exe) == "old", "old executable");
        Check(File.ReadAllText(Path.Combine(t.Target, "media")) == "one", "old assets");
        Check(File.ReadAllText(Path.Combine(t.Target, "user", "[extra]")) == "keep", "user file");
    }

    static void Scenario(string name, Action<UpdateTree> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "upd [test] 中文 " + Guid.NewGuid().ToString("N"));
        var t = new UpdateTree(Path.Combine(root, "." + App + "-update-" + Guid.NewGuid().ToString("N")), App);
        try
        {
            Directory.CreateDirectory(Path.Combine(t.Target, "user", "empty"));
            Directory.CreateDirectory(t.Stage);
            File.WriteAllText(t.Exe, "old");
            File.Copy(t.Exe, t.Helper);
            File.WriteAllText(Path.Combine(t.Target, "media"), "one");
            File.WriteAllText(Path.Combine(t.Target, "user", "[extra]"), "keep");
            File.WriteAllText(Path.Combine(t.Stage, App + ".exe"), "new");
            File.WriteAllText(Path.Combine(t.Stage, "media"), "two");
            File.WriteAllText(Path.Combine(t.Stage, "other"), "new only");
            t.Mark("owner");
            test(t);
            count++;
        }
        catch (Exception e) { throw new Exception(name, e); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    static void Swap(UpdateTree t) { t.Prepare(); t.SaveOld(); t.Activate(); }
#if PORTABLE_TEST
    // Use a short-lived process to exercise the actual launch and acknowledgement code on macOS.
    static void Child(UpdateTree t, string behavior, bool accept)
    {
        string script = Path.Combine(t.Stage, App + ".exe");
        File.WriteAllText(script, "#!/bin/sh\nset -eu\n" +
            "test \"$1\" = --updated-to && test \"$2\" = v99.0.0 && test \"$3\" = --resume-loop || exit 21\n" +
            "work=\"../.Example-update-$AIBA_UPDATE_TRIAL\"\n" + behavior + "\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        t.WriteOnce("tag", "v99.0.0");
        t.WriteOnce("resume", "--resume-loop");
        Swap(t);
        if (accept)
        {
            UpdateWorker.TryNew(t, () => true);
            Check(t.Has("committed"), "no commit");
            t.RetireBackup();
        }
        else
        {
            Refuses(() => UpdateWorker.TryNew(t, () => true));
            t.Restore();
            IsOld(t);
        }
    }
#endif
    static void Main(string[] args)
    {
#if !PORTABLE_TEST
        if (args.Length == 2)
        {
            var o = new UpdateOptions { AppName = args[0], TagPrefix = args[1] };
            var r = UpdateCore.PickLatest(UpdateCore.FetchReleases(o), o, false);
            if (r.AssetSize <= 0) throw new Exception("empty release asset");
            Console.WriteLine("Live release: " + r.Tag + " " + o.AssetName + " with SHA-256");
            return;
        }
#endif
        Scenario("cancellation retains original", t => {
            try { t.Prepare(new System.Threading.CancellationToken(true)); throw new Exception("ignored cancellation"); }
            catch (OperationCanceledException) { t.DiscardPreparation(); IsOld(t); }
        });
        Scenario("before swap", t => { t.Prepare(); Reload(t).Restore(); IsOld(t); });
        Scenario("between moves", t => {
            t.Prepare(); t.SaveOld(); Check(!Directory.Exists(t.Target), "gap");
            Reload(t).Restore(); Reload(t).Restore(); IsOld(t);
        });
        Scenario("failed launch", t => {
            Swap(t); Refuses(t.RetireBackup); Reload(t).Restore(); IsOld(t);
            Check(!File.Exists(Path.Combine(t.Target, "other")), "mixed files");
        });
        Scenario("clean unchanged failed candidate", t => {
            Swap(t); t.Restore(); Reload(t).RetireCandidate(); IsOld(t);
            Check(!Directory.Exists(t.Failed), "failed candidate still present");
        });
        Scenario("keep modified failed candidate", t => {
            Swap(t); t.Restore(); File.WriteAllText(Path.Combine(t.Failed, "user-data"), "keep");
            Refuses(t.RetireCandidate); IsOld(t);
            Check(File.Exists(Path.Combine(t.Failed, "user-data")), "unverified candidate lost");
        });
        Scenario("discard interrupted stage after restore", t => {
            t.Prepare(); t.SaveOld(); Refuses(t.RetireCandidate);
            t.Restore(); t.RetireCandidate(); IsOld(t);
            Check(!Directory.Exists(t.Stage), "stage left after restore");
        });
        Scenario("interrupted rollback", t => {
            Swap(t); Directory.Move(t.Target, t.Failed); Reload(t).Restore(); IsOld(t);
        });
        Scenario("success", t => {
            Swap(t); t.Commit(() => true); Refuses(t.Restore); Reload(t).RetireBackup();
            Check(!Directory.Exists(t.Backup) && File.ReadAllText(t.Exe) == "new", "commit");
            Check(File.ReadAllText(Path.Combine(t.Target, "media")) == "two", "new assets");
            Check(File.ReadAllText(Path.Combine(t.Target, "user", "[extra]")) == "keep", "keep extra");
            Check(Directory.Exists(Path.Combine(t.Target, "user", "empty")), "empty directory");
        });
        Scenario("bad stage", t => {
            t.Prepare(); File.Delete(Path.Combine(t.Stage, "media")); Refuses(t.SaveOld); IsOld(t);
        });
        Scenario("file added during preparation", t => {
            t.Prepare(); File.WriteAllText(Path.Combine(t.Target, "late"), "keep"); Refuses(t.SaveOld); IsOld(t);
        });
        Scenario("exit during final verification", t => {
            Swap(t); Refuses(() => t.Commit(() => false)); Refuses(t.RetireBackup);
            t.Restore(); IsOld(t);
        });
        Scenario("incomplete new tree", t => {
            Swap(t); File.Delete(Path.Combine(t.Target, "media")); Refuses(() => t.Commit(() => true)); t.Restore(); IsOld(t);
        });
        Scenario("restart after commit", t => {
            Swap(t); t.Commit(() => true); Reload(t).CheckAfterInterruption();
            Check(t.Has("committed"), "valid commit lost");
        });
        Scenario("damaged new version after interruption", t => {
            Swap(t); t.Commit(() => true); File.Delete(Path.Combine(t.Target, "media"));
            Reload(t).CheckAfterInterruption(); Reload(t).Restore(); IsOld(t);
        });
        Scenario("changed backup", t => {
            Swap(t); t.Commit(() => true); File.WriteAllText(Path.Combine(t.Backup, "late"), "keep");
            Refuses(t.RetireBackup); Check(Directory.Exists(t.Backup), "lost modified backup");
        });
        Scenario("damaged backup", t => {
            Swap(t); File.WriteAllText(Path.Combine(t.Backup, App + ".exe"), "damaged");
            Refuses(t.Restore); Check(Directory.Exists(t.Backup) && File.Exists(t.Exe), "lost backup");
        });
        Scenario("unrelated target", t => {
            t.Prepare(); t.SaveOld(); Directory.CreateDirectory(t.Target);
            File.WriteAllText(Path.Combine(t.Target, t.Marker), "not this update");
            Refuses(t.Activate); Refuses(t.Restore); Check(Directory.Exists(t.Backup), "lost original");
        });
        Scenario("foreign cleanup", t => {
            File.WriteAllText(Path.Combine(t.Work, "owner"), "someone else");
            Refuses(t.DiscardPreparation); Check(Directory.Exists(t.Work), "foreign work removed");
        });
        Scenario("pending transaction", t => { t.Mark("armed"); Refuses(t.DiscardPreparation); IsOld(t); });
        Scenario("backup protected", t => { Swap(t); Refuses(t.DiscardPreparation); Check(Directory.Exists(t.Backup), "backup removed"); });
        Scenario("discard preparation", t => { t.DiscardPreparation(); Check(!Directory.Exists(t.Work), "work left"); IsOld(t); });
        Scenario("missing compiled exe", t => { File.Delete(Path.Combine(t.Stage, App + ".exe")); Refuses(t.Prepare); IsOld(t); });
#if PORTABLE_TEST
        const string ack = "printf %s \"$AIBA_UPDATE_TRIAL\" > \"$work/ready-$$\"\n";
        Scenario("exit before ready", t => Child(t, "exit 8", false));
        Scenario("exit right after ready", t => Child(t, ack + "exec /bin/sleep 0.4", false));
        Scenario("ready and running", t => Child(t, ack + "exec /bin/sleep 2", true));
        Scenario("link refusal", t => {
            Directory.CreateSymbolicLink(Path.Combine(t.Stage, "link"), t.Target);
            Refuses(t.Prepare); Refuses(t.DiscardPreparation); IsOld(t);
        });
#endif
        Console.WriteLine("UpdateTree: " + count + " scenarios passed");
    }
}

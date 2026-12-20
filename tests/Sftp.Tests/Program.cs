using System;
using System.Linq;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    static class Program
    {
        static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
        static string Env(string n) => Environment.GetEnvironmentVariable(n) ?? throw new Exception(n + " is not set");
        static int Code(Action a) { try { a(); return -1; } catch (RemoteException ex) { Console.WriteLine("     " + ex.Message); return ex.Code; } }

        static void Main()
        {
            RemoteSite site(bool key) => new RemoteSite { Protocol = "sftp", Host = "127.0.0.1", Port = int.Parse(Env("ACN_SSH_PORT")), User = Env("ACN_SSH_USER"), KeyFile = key ? Env("ACN_SSH_KEY") : "" };
            Check(Code(() => new SshRemote(site(false), "wrong", "", (p, k) => true).Connect()) == 530, "a wrong password");
            Check(Code(() => new SshRemote(site(false), Env("ACN_SSH_PASS"), "", (p, k) => false).Connect()) == 0, "a key that is not trusted");
            string seen = "";
            foreach (var key in new[] { false, true })
                using (var c = new SshRemote(site(key), key ? "" : Env("ACN_SSH_PASS"), "", (p, k) => { seen = p + " " + k; return true; }))
                {
                    c.Connect();
                    Console.WriteLine("     " + seen + ", home " + c.Home);
                    var dir = RemoteSite.Join(c.Home, "папка с пробелом");
                    c.MakeDir(dir);
                    var f = RemoteSite.Join(dir, "файл.php");
                    var data = Enumerable.Range(0, 400000).Select(i => (byte)(i * 7)).ToArray();
                    c.Write(f, data);
                    Check(c.Read(f).SequenceEqual(data), "the same bytes");
                    Check(c.ReadFrom(f, 399990).SequenceEqual(data.Skip(399990)), "from a place in it");
                    c.Write(f, new byte[] { 1, 2, 3 });
                    Check(c.Stat(f)!.Size == 3, "overwritten with a shorter one");
                    Check(Math.Abs((c.Stat(f)!.Time - DateTime.UtcNow).TotalMinutes) < 2, "time");
                    Check(c.List(dir).Single().Path == f, "list");
                    Check(c.Stat(RemoteSite.Join(dir, "no")) == null, "no such file");
                    Check(Code(() => c.Read("/root/secret")) > 0 && c.Connected, "a refusal does not close the connection");
                    c.Rename(f, f + "2");
                    c.Delete(f + "2", false);
                    c.Delete(dir, true);
                    Check(!c.List(c.Home).Any(i => i.Path == dir), "deleted");
                    c.Dispose();
                    Check(Code(() => c.List("/")) == 0 && !c.Connected, "closed");
                }
        }
    }
}

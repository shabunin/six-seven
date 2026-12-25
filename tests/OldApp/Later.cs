using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Threading;

namespace OldApp
{
    public delegate int Many(string text, ref int number, out DateTime time, long last);
    public delegate T One<T, U>(T first, U[] rest, ref T changed) where T : struct;

    /// <summary>Calls on another thread and threads that are stopped from outside, as they were usual before there were tasks.</summary>
    public static class Later
    {
        private static int Do(string text, ref int number, out DateTime time, long last)
        {
            time = new DateTime(2000, 1, number);
            number += text.Length;
            if (last < 0) throw new InvalidOperationException("no");
            return number * 2;
        }

        public static string Delegates()
        {
            var said = new List<string>();
            var here = Thread.CurrentThread.ManagedThreadId;
            Many m = Do;
            var n = 5;
            DateTime t;
            var r = m.BeginInvoke("abc", ref n, out t, 1, null, "state");
            said.Add(r.AsyncState + " " + r.CompletedSynchronously + " " + r.AsyncWaitHandle.WaitOne(5000) + " " + r.IsCompleted);
            n = 0;
            said.Add(m.EndInvoke(ref n, out t, r) + " " + n + " " + t.Day);
            said.Add(Thrown(() => m.EndInvoke(ref n, out t, r)));

            // The way that all the books had: the end in the callback, and the delegate out of the result.
            var done = new ManualResetEvent(false);
            Func<int, int, int> add = (a, b) => a + b;
            add.BeginInvoke(3, 4, x => { var d = (Func<int, int, int>)((AsyncResult)x).AsyncDelegate; said.Add(d.EndInvoke(x) + " " + (Thread.CurrentThread.ManagedThreadId != here) + " " + x.AsyncState); done.Set(); }, 7);
            done.WaitOne(5000);

            n = 1;
            var bad = m.BeginInvoke("", ref n, out t, -1, null, null);
            said.Add(Thrown(() => m.EndInvoke(ref n, out t, bad)));
            said.Add(Thrown(() => add.EndInvoke(bad)));
            Action nothing = () => { };
            nothing.EndInvoke(nothing.BeginInvoke(null, null));
            nothing += () => { };
            said.Add(Thrown(() => nothing.BeginInvoke(null, null)));
            said.Add(Generic(9L, new[] { "a", "b" }));
            for (var i = 0; i < 3; i++) if (add.EndInvoke(add.BeginInvoke(i, i, null, null)) != 2 * i) said.Add("wrong");
            return string.Join("|", said);
        }

        private static string Generic<T>(T first, string[] rest) where T : struct
        {
            One<T, string> one = (T a, string[] b, ref T c) => { c = a; return a; };
            var x = default(T);
            var r = one.BeginInvoke(first, rest, ref x, null, null);
            return one.EndInvoke(ref x, r) + " " + x;
        }

        public static string Threads()
        {
            var said = new List<string>();
            var t = Started(() => { try { while (true) Thread.SpinWait(10); } catch (ThreadAbortException) { said.Add("caught"); } finally { said.Add("finally"); } said.Add("wrong"); });
            t.Abort();
            said.Add(t.Join(5000) + "");

            // It waits. All that is open is closed, and nothing comes after.
            foreach (var wait in new Action[] { () => Thread.Sleep(30000), () => new ManualResetEvent(false).WaitOne(), () => { lock (said) Monitor.Wait(said); } })
            {
                t = Started(() => { try { wait(); } finally { said.Add("over"); } said.Add("wrong"); });
                t.Abort();
                said.Add(t.Join(5000) + "");
            }

            t = new Thread(x => { try { while (true) Thread.SpinWait(10); } catch (ThreadAbortException) { Thread.ResetAbort(); } Thread.Sleep(1); said.Add(x + " stays"); }, 1 << 18) { IsBackground = true };
            t.Start("b");
            Thread.Sleep(100);
            t.Abort("why");
            said.Add(t.Join(5000) + "");
            // One that is over already.
            t.Abort();

            // Whoever catches all goes on only as long as that lasts.
            t = Started(() => { while (true) { try { Thread.Sleep(30000); } catch (Exception) { said.Add("all"); } } });
            t.Abort();
            said.Add(t.Join(5000) + "");

            t = Started(() => { try { Thread.CurrentThread.Abort(); } finally { said.Add("self"); } said.Add("wrong"); });
            said.Add(t.Join(5000) + "");
            said.Add(Thrown(() => Thread.ResetAbort()));
            return string.Join("|", said);
        }

        private static Thread Started(ThreadStart what)
        {
            var t = new Thread(what) { IsBackground = true };
            t.Start();
            Thread.Sleep(100);
            return t;
        }

        private static string Thrown(Action a)
        {
            try { a(); return "-"; } catch (Exception e) { return e.GetType().Name.Replace("Exception", ""); }
        }
    }
}

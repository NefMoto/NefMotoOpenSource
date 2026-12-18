/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2026  Nefarious Motorsports Inc

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

Contact by Email: nyet@nyet.org
*/

// Live K-line bench. make test skips it. make bench sets NEF_BENCH=1.
//
// The first free cable is the one under test. Plug in one cable.
// Each ecuflash line is printed as it arrives. A fast init that prints
// "Pass --slow." is the expected refusal. kwp info --slow then decides
// the session, and kwp dtc read has to agree.
// A CH340 may print the greeting retry once. An FTDI may not.

using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Sdk;

namespace NefMotoOpenSource.Tests
{
    public sealed class LiveFactAttribute : FactAttribute
    {
        public LiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("NEF_BENCH") != "1")
            {
                Skip = "set NEF_BENCH=1";
            }
        }
    }

    public class LiveBenchRulesTests
    {
        const string FtDiFree = "0  FTDI   free    K+DCAN                   A";
        const string Ch340Busy = "1  CH340  in use  USB-SERIAL CH340 (COM3)  B";

        [Fact]
        public void FirstFree_IsTheFreeRow()
        {
            Assert.True(LiveBench.TryFirstFree(FtDiFree + "\n" + Ch340Busy, out int index, out string type));
            Assert.Equal(0, index);
            Assert.Equal("FTDI", type);
        }

        [Fact]
        public void FirstFree_SkipsABusyFirstRow()
        {
            string listing = "0  FTDI   in use  K+DCAN  A\n1  CH340  free    USB-SERIAL CH340 (COM3)  B";
            Assert.True(LiveBench.TryFirstFree(listing, out int index, out string type));
            Assert.Equal(1, index);
            Assert.Equal("CH340", type);
        }

        [Fact]
        public void FirstFree_NoneWhenEveryRowIsBusy()
        {
            Assert.False(LiveBench.TryFirstFree("0  FTDI   in use  K+DCAN  A\n", out _, out _));
        }

        [Fact]
        public void Greeting_FtDiRetryFails()
        {
            Assert.NotNull(LiveBench.GreetingProblem("Sending the address again.", "FTDI"));
        }

        [Fact]
        public void Greeting_Ch340AllowsOneRetry()
        {
            Assert.Null(LiveBench.GreetingProblem("Sending the address again.", "CH340"));
        }

        [Fact]
        public void Greeting_SecondRetryFails()
        {
            string text = "Sending the address again.\nSending the address again.";
            Assert.NotNull(LiveBench.GreetingProblem(text, "CH340"));
        }

        [Fact]
        public void Greeting_MissingBlockFails()
        {
            Assert.NotNull(LiveBench.GreetingProblem("KWP1281 greeting block was not received.", "CH340"));
        }

        [Fact]
        public void Greeting_SlowMissFails()
        {
            Assert.NotNull(LiveBench.GreetingProblem("Slow init was not answered.", "FTDI"));
        }

        [Fact]
        public void Greeting_FastMissIsNotASlowMiss()
        {
            Assert.Null(LiveBench.GreetingProblem("Fast init was not answered.", "FTDI"));
        }

        [Fact]
        public void LastLine_KeepsTheCliReason()
        {
            Assert.Equal("Pass --slow.", LiveBench.LastLine("Fast init was not answered.\nPass --slow.\n", "fallback"));
        }
    }

    [CollectionDefinition("LiveBench")]
    public class LiveBenchCollection
    {
    }

    [Collection("LiveBench")]
    public class LiveBenchTests
    {
        const int CommandTimeoutMs = 180000;
        const int InfoTimeoutMs = 360000;

        [LiveFact]
        [Trait("Category", "Live")]
        public void InfoThenDtcAgrees()
        {
            using TextWriter live = LiveBench.OpenConsole();
            string exe = LiveBench.EcuflashPath();
            (int usbCode, string usbText) = LiveBench.Run(exe, CommandTimeoutMs, live, "usb");
            int index = -1;
            string cable = "";
            if ((usbCode != 0) || !LiveBench.TryFirstFree(usbText, out index, out cable))
            {
                Assert.Fail("No free cable.");
            }

            live.WriteLine("cable " + index + " " + cable);
            (int infoCode, string infoText, bool slow) = ReadInfo(exe, cable, live);
            bool held = infoText.Contains("KWP1281 Identification", StringComparison.Ordinal);
            bool kwp = infoText.Contains("KWP2000 Identification", StringComparison.Ordinal);
            if ((infoCode != 0) || (!held && !kwp))
            {
                Assert.Fail(LiveBench.LastLine(infoText, "kwp info did not open a session."));
            }

            string[] dtc = slow
                ? new[] { "kwp", "dtc", "read", "--slow" }
                : new[] { "kwp", "dtc", "read" };
            (int dtcCode, string dtcText) = LiveBench.Run(exe, CommandTimeoutMs, live, dtc);
            string? dtcProblem = LiveBench.GreetingProblem(dtcText, cable);
            bool otp = dtcText.Contains("M3/M5 OTP does not support DTC.", StringComparison.Ordinal);
            if ((dtcProblem != null) || (held && (dtcCode != 0)) || (!held && (dtcCode != 0) && !otp))
            {
                Assert.Fail(dtcProblem ?? LiveBench.LastLine(dtcText, "kwp dtc read did not agree."));
            }
        }

        (int Code, string Text, bool Slow) ReadInfo(string exe, string cable, TextWriter live)
        {
            (int code, string text) = LiveBench.Run(exe, InfoTimeoutMs, live, "kwp", "info");
            bool slow = text.Contains("Pass --slow.", StringComparison.Ordinal);
            if (slow)
            {
                live.WriteLine("Fast init refused.");
                (code, text) = LiveBench.Run(exe, InfoTimeoutMs, live, "kwp", "info", "--slow");
            }

            string? problem = LiveBench.GreetingProblem(text, cable);
            if (problem != null)
            {
                Assert.Fail(problem);
            }

            return (code, text, slow);
        }
    }

    static class LiveBench
    {
        public static bool TryFirstFree(string listing, out int index, out string type)
        {
            index = -1;
            type = "";
            foreach (string raw in listing.Split('\n'))
            {
                Match match = Regex.Match(raw.Trim(), @"^(\d+)\s+(FTDI|CH340)\s+(free|in use)\b");
                if (!match.Success || (match.Groups[3].Value != "free"))
                {
                    continue;
                }

                index = int.Parse(match.Groups[1].Value);
                type = match.Groups[2].Value;
                return true;
            }

            return false;
        }

        public static string? GreetingProblem(string text, string cable)
        {
            if (text.Contains("KWP1281 greeting block was not received.", StringComparison.Ordinal))
            {
                return "KWP1281 greeting block was not received.";
            }

            if (text.Contains("Slow init was not answered.", StringComparison.Ordinal))
            {
                return "Slow init was not answered.";
            }

            int retries = Count(text, "Sending the address again.");
            if ((cable == "FTDI") && (retries > 0))
            {
                return "FTDI sent the address again.";
            }

            if (retries > 1)
            {
                return "The address was sent again more than once.";
            }

            return null;
        }

        public static string EcuflashPath()
        {
            string location = Assembly.GetExecutingAssembly().Location;
            string binConfig = Path.GetDirectoryName(location) ?? "";
            string config = Path.GetFileName(binConfig);
            string root = Path.GetFullPath(Path.Combine(binConfig, "..", "..", ".."));
            string dir = Path.Combine(root, "ecuflash", "bin", config);
            string name = OperatingSystem.IsWindows() ? "ecuflash.exe" : "ecuflash";
            string path = Path.Combine(dir, name);
            if (!File.Exists(path))
            {
                throw new XunitException("ecuflash not found: " + path);
            }

            return path;
        }

        public static TextWriter OpenConsole()
        {
            // The test host replaces Console.Error. The original stream is what make prints.
            return new StreamWriter(Console.OpenStandardError(), Console.Error.Encoding, leaveOpen: true)
            {
                AutoFlush = true
            };
        }

        public static string LastLine(string text, string fallback)
        {
            string last = fallback;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length > 0)
                {
                    last = line;
                }
            }

            return last;
        }

        public static (int Code, string Text) Run(string exe, int timeoutMs, TextWriter live, params string[] args)
        {
            live.WriteLine("+ ecuflash " + string.Join(" ", args));
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe)
            };
            foreach (string arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            var text = new StringBuilder();
            var gate = new object();
            using var process = new Process { StartInfo = start };
            DataReceivedEventHandler take = (_, row) =>
            {
                if (row.Data == null)
                {
                    return;
                }

                lock (gate)
                {
                    text.AppendLine(row.Data);
                    live.WriteLine(row.Data);
                }
            };
            process.OutputDataReceived += take;
            process.ErrorDataReceived += take;
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(timeoutMs))
            {
                try
                {
                    process.Kill(true);
                }
                catch (Exception)
                {
                }

                process.WaitForExit(5000);
                lock (gate)
                {
                    text.AppendLine("ecuflash timed out");
                    live.WriteLine("ecuflash timed out");
                    return (124, text.ToString());
                }
            }

            process.WaitForExit();
            lock (gate)
            {
                return (process.ExitCode, text.ToString());
            }
        }

        static int Count(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }

            return count;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:

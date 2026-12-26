using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace AMQCleaner
{
    public sealed class CleanupEngine
    {
        private sealed record Rule(CleanupKind Kind, string Name, string Path, bool Recursive);
        private sealed record TreeScan(long Total, List<FileCandidate> Candidates, int Inaccessible);
        private const FileAttributes Protected = FileAttributes.ReparsePoint |
            FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden;
        private static string LocalRoot => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static string RoamingRoot => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        private static List<Rule> Rules()
        {
            if (string.IsNullOrWhiteSpace(LocalRoot) || string.IsNullOrWhiteSpace(RoamingRoot))
                throw new IOException("User profile folders are unavailable.");

            return new List<Rule>
            {
                new(CleanupKind.OldTemp, "Old temporary files (7+ days)", Path.Combine(LocalRoot, "Temp"), false),
                new(CleanupKind.Nvidia, "NVIDIA shader cache", Path.Combine(LocalRoot, @"NVIDIA\DXCache"), false),
                new(CleanupKind.Npm, "npm package cache", Path.Combine(LocalRoot, "npm-cache"), true),
                new(CleanupKind.Pip, "pip package cache", Path.Combine(LocalRoot, @"pip\Cache"), true),
                new(CleanupKind.VsCodeVsix, "VS Code extension installers", Path.Combine(RoamingRoot, @"Code\CachedExtensionVSIXs"), true),
                new(CleanupKind.VsCodeData, "VS Code cached data", Path.Combine(RoamingRoot, @"Code\CachedData"), true),
                new(CleanupKind.DartAnalysis, "Dart analysis cache", Path.Combine(LocalRoot, @".dartServer\.analysis-driver"), true),
                new(CleanupKind.DartPackageDetails, "Dart package details cache", Path.Combine(LocalRoot, @".dartServer\.pub-package-details-cache"), true)
            };
        }

        private static bool IsCommandRule(Rule rule) =>
            rule.Kind is CleanupKind.Npm or CleanupKind.Pip;

        // Reject junctions and symbolic links in the entire directory chain.
        private static void EnsureOrdinaryDirectory(string path)
        {
            for (DirectoryInfo? dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            {
                if (!dir.Exists) throw new DirectoryNotFoundException(dir.FullName);
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Redirected directory blocked: " + dir.FullName);
            }
        }

        private static bool PathEquals(string a, string b) =>
            string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

        private static bool Inside(string file, string root)
        {
            string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsEligible(FileInfo info, Rule rule, DateTime cutoff)
        {
            if (!info.Exists || (info.Attributes & Protected) != 0 || !Inside(info.FullName, rule.Path))
                return false;

            if (!rule.Recursive && !PathEquals(info.DirectoryName!, rule.Path))
                return false;

            if (rule.Kind == CleanupKind.OldTemp)
                return string.Equals(info.Extension, ".tmp", StringComparison.OrdinalIgnoreCase)
                    && info.CreationTimeUtc <= cutoff && info.LastWriteTimeUtc <= cutoff;

            return !IsCommandRule(rule);
        }

        // Measure logical file sizes, never traverse reparse points.
        private static TreeScan ReadTree(Rule rule)
        {
            var items = new List<FileCandidate>();
            if (!Directory.Exists(rule.Path)) return new TreeScan(0, items, 0);
            EnsureOrdinaryDirectory(rule.Path);

            long total = 0;
            int inaccessible = 0;
            var folders = new Stack<string>();
            folders.Push(rule.Path);
            DateTime cutoff = DateTime.UtcNow.AddDays(-7);

            while (folders.Count > 0)
            {
                string current = folders.Pop();
                string[] entries;
                try
                {
                    EnsureOrdinaryDirectory(current);
                    entries = Directory.GetFileSystemEntries(current);
                }
                catch (IOException) { inaccessible++; continue; }
                catch (UnauthorizedAccessException) { inaccessible++; continue; }

                foreach (string entry in entries)
                {
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(entry);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) { inaccessible++; continue; }
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            folders.Push(entry);
                            continue;
                        }

                        FileInfo info = new FileInfo(entry);
                        if (!info.Exists) continue;
                        total += info.Length;

                        if (!IsCommandRule(rule) && IsEligible(info, rule, cutoff))
                            items.Add(new FileCandidate(info.FullName, info.Length,
                                info.CreationTimeUtc, info.LastWriteTimeUtc));
                    }
                    catch (IOException) { inaccessible++; }
                    catch (UnauthorizedAccessException) { inaccessible++; }
                }
            }
            return new TreeScan(total, items, inaccessible);
        }

        private static ScanResult ScanRule(Rule rule)
        {
            try
            {
                bool exists = Directory.Exists(rule.Path);
                TreeScan data = ReadTree(rule);
                long estimate = IsCommandRule(rule) ? data.Total : data.Candidates.Sum(x => x.Length);
                bool canClean = exists && estimate > 0 &&
                    (!IsCommandRule(rule) || data.Inaccessible == 0);
                string status = !exists ? "Not found" :
                    IsCommandRule(rule) && data.Inaccessible > 0 ? "Blocked: partial or redirected data" :
                    estimate == 0 ? "No eligible files" :
                    IsCommandRule(rule) ? "Command estimate" :
                    rule.Kind == CleanupKind.OldTemp ? "Old .tmp files only" : "Eligible cache files";

                if (data.Inaccessible > 0 && !IsCommandRule(rule)) status += " (partial scan)";

                return new ScanResult
                {
                    Kind = rule.Kind,
                    Name = rule.Name,
                    FolderPath = rule.Path,
                    TotalBytes = data.Total,
                    CandidateBytes = estimate,
                    CanClean = canClean,
                    Status = status,
                    Candidates = data.Candidates
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ScanResult
                {
                    Kind = rule.Kind,
                    Name = rule.Name,
                    FolderPath = rule.Path,
                    Status = "Blocked: " + ex.Message
                };
            }
        }

        public Task<List<ScanResult>> ScanAsync() =>
            Task.Run(() => Rules().Select(ScanRule).ToList());

        private static bool ProcessRunning(params string[] names)
        {
            foreach (string name in names)
            {
                var processes = Process.GetProcessesByName(name);
                bool running = processes.Length > 0;
                foreach (var process in processes) process.Dispose();
                if (running) return true;
            }
            return false;
        }

        private static void CheckKnownActivePrograms(Rule rule)
        {
            if (rule.Kind is CleanupKind.VsCodeData or CleanupKind.VsCodeVsix)
            {
                if (ProcessRunning("Code", "Code - Insiders", "VSCodium"))
                    throw new IOException("Close VS Code before cleaning its cache.");
            }
            if (rule.Kind is CleanupKind.DartAnalysis or CleanupKind.DartPackageDetails)
            {
                if (ProcessRunning("dart", "dartaotruntime", "studio64", "Code"))
                    throw new IOException("Close Dart / Flutter tools, Android Studio and VS Code first.");
            }
            if (rule.Kind == CleanupKind.OldTemp && ProcessRunning("msiexec", "vs_installer", "vs_installershell", "winget"))
                throw new IOException("An installer may be active. Wait for it to finish.");
        }

        private static CleanupOutcome CleanDirect(Rule rule, List<FileCandidate> candidates)
        {
            EnsureOrdinaryDirectory(rule.Path);
            long removed = 0;
            int deleted = 0, skipped = 0;
            DateTime cutoff = DateTime.UtcNow.AddDays(-7);

            // Only files already seen during the previous scan are eligible.
            foreach (FileCandidate candidate in candidates)
            {
                try
                {
                    if (!Inside(candidate.Path, rule.Path)) { skipped++; continue; }
                    var info = new FileInfo(candidate.Path);
                    if (!info.Exists || info.DirectoryName == null) { skipped++; continue; }
                    EnsureOrdinaryDirectory(info.DirectoryName);
                    if (!IsEligible(info, rule, cutoff) || info.Length != candidate.Length ||
                        info.LastWriteTimeUtc != candidate.ModifiedUtc || info.CreationTimeUtc != candidate.CreatedUtc)
                    { skipped++; continue; }

                    // Best-effort access check; it does not guarantee absence of all races.
                    using (var stream = File.Open(info.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        if (stream.Length != candidate.Length) { skipped++; continue; }
                    }
                    File.Delete(info.FullName);
                    removed += candidate.Length;
                    deleted++;
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
            }
            return new CleanupOutcome(rule.Name, removed, deleted, skipped,
                $"Deleted: {deleted}; skipped: {skipped}. Empty folders retained.");
        }

        private static async Task RunCacheCommandAsync(Rule rule)
        {
            EnsureOrdinaryDirectory(rule.Path);

            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                WorkingDirectory = Environment.SystemDirectory,
                Arguments = rule.Kind == CleanupKind.Npm ? "/d /c npm cache clean --force" : "/d /c pip cache purge",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (rule.Kind == CleanupKind.Npm) info.Environment["npm_config_cache"] = rule.Path;
            else info.Environment["PIP_CACHE_DIR"] = rule.Path;

            using Process process = Process.Start(info) ?? throw new IOException("Could not launch cache command.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string output = await stdout;
            string error = await stderr;
            if (process.ExitCode != 0)
                throw new IOException($"Command exit {process.ExitCode}: {error} {output}".Trim());
        }

        public Task<CleanupOutcome> CleanAsync(ScanResult item) => Task.Run(async () =>
        {
            Rule rule = Rules().First(r => r.Kind == item.Kind);
            if (!item.CanClean || !PathEquals(item.FolderPath, rule.Path))
                throw new IOException("The scan result is not eligible. Scan again.");
            CheckKnownActivePrograms(rule);

            if (!IsCommandRule(rule)) return CleanDirect(rule, item.Candidates);

            TreeScan before = ReadTree(rule);
            if (before.Inaccessible != 0) throw new IOException("Cannot clean a partially accessible cache.");
            await RunCacheCommandAsync(rule);
            TreeScan after = ReadTree(rule);
            long reduction = after.Inaccessible == 0 ? Math.Max(0, before.Total - after.Total) : 0;
            return new CleanupOutcome(rule.Name, reduction, 0, 0,
                after.Inaccessible == 0 ? "Command succeeded; folder size difference measured." :
                    "Command succeeded; post-scan incomplete, reduction unknown.");
        });

        // The self-test is deliberately isolated from the user's real Temp directory.
        public Task<string> TestTempRulesAsync() => Task.Run(() =>
        {
            EnsureOrdinaryDirectory(LocalRoot);
            string root = Path.Combine(LocalRoot, "AMQCleaner_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            EnsureOrdinaryDirectory(root);
            string child = Path.Combine(root, "subfolder");
            Directory.CreateDirectory(child);
            string old = Path.Combine(root, "old.tmp"), fresh = Path.Combine(root, "new.tmp"),
                text = Path.Combine(root, "important.txt"), nested = Path.Combine(child, "old.tmp");
            string[] testFiles = { old, fresh, text, nested };
            try
            {
                foreach (var file in testFiles) File.WriteAllText(file, "AMQ Cleaner isolated test");
                foreach (var file in new[] { old, text, nested })
                {
                    File.SetCreationTimeUtc(file, DateTime.UtcNow.AddDays(-8));
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-8));
                }
                var rule = new Rule(CleanupKind.OldTemp, "Temp self-test", root, false);
                TreeScan scan = ReadTree(rule);
                bool eligible = scan.Candidates.Count == 1 && PathEquals(scan.Candidates[0].Path, old);
                // Do not delete even test data if the scan itself failed.
                if (!eligible) return "FAIL: expected exactly old.tmp to be eligible.";
                CleanupOutcome result = CleanDirect(rule, scan.Candidates);
                bool oldPassed = !File.Exists(old), newPassed = File.Exists(fresh),
                    textPassed = File.Exists(text), nestedPassed = File.Exists(nested);
                bool passed = result.Deleted == 1 && oldPassed && newPassed && textPassed && nestedPassed;
                return $"{(passed ? "PASS" : "FAIL")} — isolated Temp test\n" +
                    $"Old .tmp deleted: {oldPassed}\nRecent .tmp retained: {newPassed}\n" +
                    $"Old .txt retained: {textPassed}\nNested .tmp retained: {nestedPassed}";
            }
            finally
            {
                // Only clean up the four files that this test created; never recurse.
                foreach (var file in testFiles)
                {
                    try { if (File.Exists(file)) File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                try { Directory.Delete(child, false); Directory.Delete(root, false); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        });

        private static string HistoryPath => Path.Combine(LocalRoot, "AMQCleaner", "cleanup-history.txt");

        public void SaveHistory(IEnumerable<string> lines)
        {
            string dir = Path.GetDirectoryName(HistoryPath)!;
            EnsureOrdinaryDirectory(LocalRoot);
            Directory.CreateDirectory(dir);
            EnsureOrdinaryDirectory(dir);
            if (File.Exists(HistoryPath) && (File.GetAttributes(HistoryPath) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Redirected history file blocked.");
            File.AppendAllLines(HistoryPath, new[] { $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} ---" }.Concat(lines));
        }

        public string ReadHistory()
        {
            if (!File.Exists(HistoryPath)) return "No cleanup history yet.";
            EnsureOrdinaryDirectory(Path.GetDirectoryName(HistoryPath)!);
            if ((File.GetAttributes(HistoryPath) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Redirected history file blocked.");
            return string.Join(Environment.NewLine, File.ReadLines(HistoryPath).TakeLast(60));
        }
    }
}

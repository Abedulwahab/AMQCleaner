using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AMQCleaner
{
    public partial class MainWindow : Window
    {
        private readonly CleanupEngine engine = new();
        private List<ScanResult> results = new();
        private bool busy;

        public MainWindow()
        {
            InitializeComponent();
            LoadDrives();
            UpdateSelectionSummary();
        }

        private void LoadDrives()
        {
            DrivesComboBox.Items.Clear();
            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    try { if (drive.IsReady) DrivesComboBox.Items.Add(drive.Name); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                string systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
                if (DrivesComboBox.Items.Contains(systemDrive))
                    DrivesComboBox.SelectedItem = systemDrive;
                else if (DrivesComboBox.Items.Count > 0)
                    DrivesComboBox.SelectedIndex = 0;
                ReadSelectedDrive();
            }
            catch (Exception ex) { DiskStatus.Text = ex.Message; }
        }

        private void ReadSelectedDrive()
        {
            if (DrivesComboBox.SelectedItem is not string name) return;
            try
            {
                var drive = new DriveInfo(name);
                if (!drive.IsReady || drive.TotalSize == 0) throw new IOException("Drive is not ready.");

                double total = drive.TotalSize / 1073741824.0;
                double available = drive.AvailableFreeSpace / 1073741824.0;
                double used = (drive.TotalSize - drive.TotalFreeSpace) / 1073741824.0;
                double percentage = Math.Clamp(used / total * 100, 0, 100);

                TotalText.Text = $"{total:F2} GiB";
                FreeText.Text = $"{available:F2} GiB";
                UsedText.Text = $"{used:F2} GiB";
                UsageText.Text = $"{percentage:F1}% used";
                DiskProgress.Value = percentage;
                DiskProgress.Foreground = percentage >= 90 ? Brushes.Tomato :
                    percentage >= 75 ? Brushes.Orange : Brushes.MediumSeaGreen;
                DiskStatus.Text = $"{drive.Name}  •  {drive.DriveFormat}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiskStatus.Text = ex.Message;
                TotalText.Text = FreeText.Text = UsedText.Text = "—";
                UsageText.Text = "Unavailable";
                DiskProgress.Value = 0;
            }
        }

        private void ScanButton_Click(object sender, RoutedEventArgs e)
        {
            LoadDrives();
        }

        private void DrivesComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ReadSelectedDrive();
        }

        private void SetBusy(bool value)
        {
            busy = value;
            ScanButton.IsEnabled = !value;
            DrivesComboBox.IsEnabled = !value;
            TempScanButton.IsEnabled = !value;
            ResultsGrid.IsEnabled = !value;
            HistoryButton.IsEnabled = !value;
            TestButton.IsEnabled = !value;
            SelectAllButton.IsEnabled = !value;
            ClearButton.IsEnabled = !value;
            WorkProgress.IsIndeterminate = value;
            WorkProgress.Visibility = value ? Visibility.Visible : Visibility.Hidden;
            UpdateSelectionSummary();
        }

        private void UpdateSelectionSummary()
        {
            var selected = results.Where(x => x.IsSelected && x.CanClean).ToList();
            long bytes = selected.Sum(x => x.CandidateBytes);
            SelectedSummary.Text = $"{selected.Count} selected  •  {bytes / 1048576.0:F2} MiB estimated";
            ReviewButton.IsEnabled = !busy && selected.Count > 0;
            CleanButton.IsEnabled = !busy && selected.Count > 0;
        }

        private void Result_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ScanResult.IsSelected)) UpdateSelectionSummary();
        }

        private async Task ScanResultsAsync()
        {
            List<ScanResult> fresh = await engine.ScanAsync();
            foreach (var item in results) item.PropertyChanged -= Result_PropertyChanged;
            results = fresh;
            foreach (var item in results) item.PropertyChanged += Result_PropertyChanged;
            ResultsGrid.ItemsSource = results;
            FindingsText.Text = $"{results.Count} categories  •  {results.Sum(x => x.TotalBytes) / 1048576.0:F2} MiB scanned";
            UpdateSelectionSummary();
        }

        private async void TempScanButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            SetBusy(true);
            StatusText.Text = "Scanning user caches…";
            try
            {
                await ScanResultsAsync();
                StatusText.Text = "Scan complete. Choose categories to review or clean.";
            }
            catch (Exception ex)
            {
                // A failed scan must not leave stale cleanup choices active.
                foreach (var item in results) item.PropertyChanged -= Result_PropertyChanged;
                results = new List<ScanResult>();
                ResultsGrid.ItemsSource = results;
                FindingsText.Text = "Scan failed";
                StatusText.Text = "Scan error: " + ex.Message;
            }
            finally { SetBusy(false); }
        }

        private void SelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            foreach (var item in results.Where(x => x.CanClean)) item.IsSelected = true;
            UpdateSelectionSummary();
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in results) item.IsSelected = false;
            UpdateSelectionSummary();
        }

        private List<ScanResult> Selected() => results.Where(x => x.IsSelected && x.CanClean).ToList();

        private void ReviewButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = Selected();
            if (selected.Count == 0) return;
            string summary = string.Join("\n", selected.Select(x =>
                $"{x.Name} — {x.CandidateMB:F2} MiB\n{x.FolderPath}"));
            MessageBox.Show(this, summary +
                $"\n\nEstimated total: {selected.Sum(x => x.CandidateBytes) / 1048576.0:F2} MiB" +
                "\nActual cleanup may be smaller. No files have been deleted.",
                "Review selection", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void CleanButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            var selected = Selected();
            if (selected.Count == 0) return;
            string names = string.Join("\n", selected.Select(x => "• " + x.Name));

            if (MessageBox.Show(this, names +
                $"\n\nEstimated: {selected.Sum(x => x.CandidateBytes) / 1048576.0:F2} MiB." +
                "\nSelected cache files will be permanently removed. Close games, graphics tools, IDEs and package installations. Wait for active updates/installers to finish." +
                "\nCached packages/shaders may need to be downloaded or rebuilt later. Continue?",
                "Confirm cleanup", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;

            SetBusy(true);
            CleanButton.Content = "Cleaning…";
            long removed = 0;
            int succeeded = 0, failed = 0;
            var report = new List<string>();

            try
            {
                foreach (var item in selected)
                {
                    StatusText.Text = "Cleaning " + item.Name + "…";
                    try
                    {
                        CleanupOutcome outcome = await engine.CleanAsync(item);
                        removed += outcome.BytesRemoved;
                        succeeded++;
                        report.Add($"{outcome.Name}: {outcome.BytesRemoved / 1048576.0:F2} MiB — {outcome.Detail}");
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        report.Add(item.Name + ": failed/skipped — " + ex.Message);
                    }
                }

                string headline = $"{removed / 1048576.0:F2} MiB reported reduction; {succeeded} completed, {failed} blocked/failed.";
                LastCleanText.Text = headline;
                report.Insert(0, headline);
                // Save the cleanup result even if a later rescan cannot run.
                try { engine.SaveHistory(report); }
                catch (Exception ex) { report.Add("History could not be saved: " + ex.Message); }

                try { await ScanResultsAsync(); ReadSelectedDrive(); }
                catch (Exception ex)
                {
                    foreach (var item in results) item.PropertyChanged -= Result_PropertyChanged;
                    results = new List<ScanResult>();
                    ResultsGrid.ItemsSource = results;
                    FindingsText.Text = "Rescan failed";
                    report.Add("Rescan failed; scan again: " + ex.Message);
                }

                StatusText.Text = headline;
                ShowReport("Cleanup report", string.Join("\n\n", report) +
                    "\n\nReported bytes are logical file sizes or cache-folder reductions, not a guaranteed increase in physical free space.");
            }
            finally
            {
                CleanButton.Content = "Clean selected";
                SetBusy(false);
            }
        }

        private void HistoryButton_Click(object sender, RoutedEventArgs e)
        {
            try { ShowReport("Cleanup history", engine.ReadHistory()); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "History error"); }
        }

        private async void TestButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            SetBusy(true);
            StatusText.Text = "Running isolated Temp self-test…";
            try
            {
                string test = await engine.TestTempRulesAsync();
                StatusText.Text = test.StartsWith("PASS", StringComparison.Ordinal) ?
                    "Temp self-test passed." : "Temp self-test failed. Review the result.";
                MessageBox.Show(this, test, "Isolated Temp test");
            }
            catch (Exception ex)
            {
                StatusText.Text = "Temp self-test could not run.";
                MessageBox.Show(this, ex.Message, "Test error");
            }
            finally { SetBusy(false); }
        }

        private void ShowReport(string title, string report)
        {
            var text = new TextBox
            {
                Text = report,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(16),
                Background = new SolidColorBrush(Color.FromRgb(20, 29, 44)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                FontSize = 14
            };
            var window = new Window
            {
                Title = title,
                Owner = this,
                Width = 650,
                Height = 430,
                MinWidth = 350,
                MinHeight = 220,
                Content = text,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            window.ShowDialog();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (busy)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Please wait for the current operation to finish.");
            }
            base.OnClosing(e);
        }
    }
}

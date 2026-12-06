using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ShellIconOverlayIdentifierSorter
{
    /// <summary>
    ///     Stores all the data from
    ///     Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers
    ///     Computer\HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers\
    /// </summary>
    internal class overlay : INotifyPropertyChanged
    {
        private int _nr;

        /// <summary>
        ///     Row number.
        /// </summary>
        public int nr
        {
            get => _nr;
            set
            {
                _nr = value;
                NotifyPropertyChanged("nr");
                NotifyPropertyChanged("active");
            }
        }

        /// <summary>
        ///     Keyname without the leading spaces. A fallback icon file must have this name.
        /// </summary>
        public string name { get; set; }

        /// <summary>
        ///     The registry key's actual name, leading spaces included
        /// </summary>
        public string keyName { get; set; }

        /// <summary>
        ///     The icon
        /// </summary>
        public System.Windows.Media.ImageSource icon { get; set; }

        /// <summary>
        ///     The path to the dll that contains the icon (just for show)
        /// </summary>
        public string dll { get; set; }

        /// <summary>
        ///     How many spaces of indentation is necessary to achieve the right sort order
        /// </summary>
        public int indent { get; set; }

        /// <summary>
        ///     Grays out the background for the rest of the rows
        /// </summary>
        public bool active => nr > 14;

        public event PropertyChangedEventHandler PropertyChanged;

        public void NotifyPropertyChanged(string propName)
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(propName));
        }
    }

    /// <summary>
    ///     Stores whatever icons and pictures it can find in the "icons" folder
    /// </summary>
    internal class icon
    {
        public string name { get; set; }
        public BitmapImage image { get; set; }
    }

    /// <summary>
    ///     Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // The 64-bit key is the one Explorer uses (and that the list shows); 32-bit programs use the WOW6432Node one
        private const string rootKey =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers";

        private const string rootKey2 =
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers";

        private static readonly string[] ImageExtensions = { ".png", ".ico", ".bmp", ".gif", ".jpg", ".jpeg" };

        private readonly ListViewDragDropManager<overlay> _dragMgr;
        private readonly List<icon> _iconList = new List<icon>();
        private readonly ObservableCollection<overlay> _overlayList = new ObservableCollection<overlay>();

        public MainWindow()
        {
            InitializeComponent();

            if (!IsElevated)
            {
                MessageBox.Show("Need to run as administrator. You can look, but you can't save", "Run as admin",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                saveButton.IsEnabled = false;
                deleteDuplicatesButton.IsEnabled = false;
            }

            RefreshList();

            // Enable drag and drop
            _dragMgr = new ListViewDragDropManager<overlay>(listView)
            {
                ShowDragAdorner = true,
                DragAdornerOpacity = 0.5
            };
            _dragMgr.ProcessDrop += dragMgr_ProcessDrop;

            Title += " " + Updater.CurrentVersion.ToString(3);
            Updater.CleanUp();
            Loaded += async (_, _) => await Updater.CheckAsync(this);
        }

        private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
        {
            await Updater.CheckAsync(this, false);
        }

        /// <summary>
        ///     Check that the program is running with elevated rights
        /// </summary>
        public bool IsElevated =>
            new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        private void RefreshList()
        {
            GetIconFiles();

            GetRegistryKeys();

            listView.ItemsSource = _overlayList;
        }

        /// <summary>
        ///     Get all the registry keys from
        ///     HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers
        /// </summary>
        private void GetRegistryKeys()
        {
            _overlayList.Clear();
            var nr = 0;
            using var key = Registry.LocalMachine.OpenSubKey(rootKey);
            if (key == null) return;

            foreach (var v in key.GetSubKeyNames())
            {
                nr++;
                string keyValue;
                using (var sub = key.OpenSubKey(v))
                    keyValue = sub?.GetValue(null) as string;

                // Try to find the DLL file providing the icon
                string inprocValue = null;
                if (!string.IsNullOrEmpty(keyValue))
                    try
                    {
                        using var inproc = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + keyValue + @"\InProcServer32");
                        inprocValue = inproc?.GetValue(null) as string;
                    }
                    catch
                    {
                        // ignored
                    }

                var overlay = new overlay
                {
                    nr = nr,
                    name = v.Trim(),
                    keyName = v,
                    // Ask the handler for the icon it actually draws; a file in the icons folder is only a
                    // fallback for handlers that don't say (e.g. TortoiseOverlays' unused slots)
                    icon = OverlayIconExtractor.Get(keyValue)
                           ?? _iconList.FirstOrDefault(c => string.Equals(c.name, v.Trim(), StringComparison.OrdinalIgnoreCase))?.image,
                    dll = inprocValue ?? ""
                };

                _overlayList.Add(overlay);
            }
        }

        /// <summary>
        ///     Get icon files from the icons folder. The file names will later be matched with the registry key name
        /// </summary>
        private void GetIconFiles()
        {
            _iconList.Clear();
            var files = Directory.GetFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));
            foreach (var file in files)
                try
                {
                    using var bitmap = new Bitmap(file);
                    using var trimmed = Crop(bitmap);
                    _iconList.Add(new icon
                    {
                        name = Path.GetFileNameWithoutExtension(file).Trim(),
                        image = trimmed.ToBitmapImage()
                    });
                }
                catch
                {
                    // not an image we can read
                }
        }

        /// <summary>
        ///     Cuts away the transparent or white border around a picture
        /// </summary>
        private static Bitmap Crop(Bitmap bmp)
        {
            static bool IsBackground(Color c) => c.A == 0 || c.ToArgb() == Color.White.ToArgb();

            int left = bmp.Width, top = bmp.Height, right = -1, bottom = -1;
            for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++)
            {
                if (IsBackground(bmp.GetPixel(x, y))) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }

            // Nothing but background: keep the picture as it is
            if (right < 0) return new Bitmap(bmp);

            return bmp.Clone(new Rectangle(left, top, right - left + 1, bottom - top + 1), bmp.PixelFormat);
        }

        /// <summary>
        ///     Handles the drag and drop in the list
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void dragMgr_ProcessDrop(object sender, ProcessDropEventArgs<overlay> e)
        {
            // This shows how to customize the behavior of a drop.
            // Here we perform a swap, instead of just moving the dropped item.

            var higherIdx = Math.Max(e.OldIndex, e.NewIndex);
            var lowerIdx = Math.Min(e.OldIndex, e.NewIndex);

            if (lowerIdx < 0)
            {
                // The item came from the lower ListView
                // so just insert it.
                e.ItemsSource.Insert(higherIdx, e.DataItem);
            }
            else
            {
                // null values will cause an error when calling Move.
                // It looks like a bug in ObservableCollection to me.
                if (e.ItemsSource[lowerIdx] == null ||
                    e.ItemsSource[higherIdx] == null)
                    return;

                // The item came from the ListView into which
                // it was dropped, so swap it with the item
                // at the target index.
                if (e.OldIndex > -1)
                    e.ItemsSource.Move(e.OldIndex, e.NewIndex);
                else
                    e.ItemsSource.Insert(e.NewIndex, e.DataItem);
            }

            var nr = 0;
            foreach (var item in _overlayList)
                item.nr = ++nr;

            // Set this to 'Move' so that the OnListViewDrop knows to
            // remove the item from the other ListView.
            e.Effects = DragDropEffects.Move;
        }

        /// <summary>
        ///     Saves the order in the list to the registry, by renaming the keys with leading spaces
        /// </summary>
        private void SaveOnClick(object sender, RoutedEventArgs e)
        {
            if (_overlayList.Count == 0) return;

            if (HasDuplicates(rootKey) || HasDuplicates(rootKey2))
            {
                MessageBox.Show(this,
                    "Some entries are in the registry more than once. Click \"Delete duplicates\" first, then sort and save.",
                    "Duplicates", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var order = _overlayList.Select(o => o.name).ToList();
            var failed = new List<string>();
            failed.AddRange(ApplyOrder(rootKey, order));
            failed.AddRange(ApplyOrder(rootKey2, order).Select(n => n + " (WOW6432Node)"));

            RefreshList();

            if (failed.Count > 0)
                MessageBox.Show(this,
                    "These entries couldn't be changed (probably write protected) and were skipped:\n\n" +
                    string.Join("\n", failed),
                    "Some entries skipped", MessageBoxButton.OK, MessageBoxImage.Warning);

            RestartExplorer();
        }

        /// <summary>
        ///     Renames the keys under <paramref name="root" /> so that the registry lists them in the given order.
        ///     Returns the names it couldn't change.
        /// </summary>
        private static List<string> ApplyOrder(string root, IList<string> order)
        {
            var failed = new List<string>();
            using var key = Registry.LocalMachine.OpenSubKey(root, true);
            if (key == null) return failed;

            var existing = key.GetSubKeyNames().ToDictionary(n => n.Trim(), StringComparer.OrdinalIgnoreCase);
            var names = order.Where(existing.ContainsKey).ToList();
            if (names.Count == 0) return failed;

            // The registry lists keys sorted case-insensitively, and a space sorts before any letter.
            // Every time the next name would sort before the current one, it needs one space less than the current.
            var indent = new int[names.Count];
            for (var i = 1; i < names.Count; i++)
                indent[i] = indent[i - 1] +
                            (string.Compare(names[i - 1], names[i], StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0);
            var max = indent[names.Count - 1];

            for (var i = 0; i < names.Count; i++)
            {
                var oldName = existing[names[i]];
                var newName = new string(' ', max - indent[i]) + names[i];
                if (newName == oldName) continue;

                try
                {
                    // A registry key can't be renamed: copy it to the new name, then delete the old one
                    using (var source = key.OpenSubKey(oldName))
                    using (var target = key.CreateSubKey(newName))
                        CopyKey(source, target);
                    try
                    {
                        key.DeleteSubKeyTree(oldName);
                    }
                    catch
                    {
                        key.DeleteSubKeyTree(newName, false);
                        throw;
                    }
                }
                catch
                {
                    failed.Add(names[i]);
                }
            }

            return failed;
        }

        private static void CopyKey(RegistryKey source, RegistryKey target)
        {
            foreach (var value in source.GetValueNames())
                target.SetValue(value, source.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                    source.GetValueKind(value));

            foreach (var name in source.GetSubKeyNames())
            {
                using var s = source.OpenSubKey(name);
                using var t = target.CreateSubKey(name);
                CopyKey(s, t);
            }
        }

        private static bool HasDuplicates(string root)
        {
            using var key = Registry.LocalMachine.OpenSubKey(root);
            if (key == null) return false;
            var names = key.GetSubKeyNames().Select(n => n.Trim()).ToList();
            return names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count;
        }

        private void RestartExplorer()
        {
            var answer = MessageBox.Show(this,
                "Would you like to restart explorer to make the changes come into effect?",
                "Restart explorer",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
                return;

            // Only this user's Explorer, not those of other users logged on to the same PC
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName("explorer").Where(p => p.SessionId == session))
                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch
                {
                    // already gone
                }

            // Windows normally starts it again by itself; start it if it hasn't
            System.Threading.Thread.Sleep(2000);
            if (!Process.GetProcessesByName("explorer").Any(p => p.SessionId == session))
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        }

        /// <summary>
        ///     Deletes every key whose name (without leading spaces) is already there, keeping the one listed first
        /// </summary>
        private void DeleteDuplicates_Click(object sender, RoutedEventArgs e)
        {
            var failed = new List<string>();
            foreach (var root in new[] { rootKey, rootKey2 })
            {
                using var key = Registry.LocalMachine.OpenSubKey(root, true);
                if (key == null) continue;

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var v in key.GetSubKeyNames())
                {
                    if (seen.Add(v.Trim())) continue;
                    try
                    {
                        key.DeleteSubKeyTree(v);
                    }
                    catch
                    {
                        failed.Add(v.Trim() + (root == rootKey2 ? " (WOW6432Node)" : ""));
                    }
                }
            }

            RefreshList();

            if (failed.Count > 0)
                MessageBox.Show(this, "These duplicates couldn't be deleted:\n\n" + string.Join("\n", failed),
                    "Delete duplicates", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static class ExensionMethods
    {
        /// <summary>
        ///     https://stackoverflow.com/questions/6484357/converting-bitmapimage-to-bitmap-and-vice-versa from LawMan
        /// </summary>
        public static BitmapImage ToBitmapImage(this Bitmap bitmap)
        {
            using (var memory = new MemoryStream())
            {
                bitmap.Save(memory, ImageFormat.Png);
                memory.Position = 0;

                var bitmapImage = new BitmapImage();
                bitmapImage.BeginInit();
                bitmapImage.StreamSource = memory;
                bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                bitmapImage.EndInit();
                bitmapImage.Freeze();

                return bitmapImage;
            }
        }
    }
}
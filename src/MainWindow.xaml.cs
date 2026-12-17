using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EzFlowEtabs
{
    internal class Row : INotifyPropertyChanged
    {
        public readonly ColumnResult R;
        private readonly ColumnState _now;
        private readonly Action _changed;
        private bool _checked;

        public Row(ColumnResult r, ColumnState now, int storyIndex, Action changed)
        {
            R = r; _now = now; StoryIndex = storyIndex; _changed = changed;
            _checked = r.CanApply && !r.NeedsReview;
        }

        public bool IsChecked { get => _checked; set { Set(value); _changed(); } }
        public void Set(bool v) { _checked = v && CanApply; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked))); }
        public event PropertyChangedEventHandler PropertyChanged;

        public bool CanApply => R.CanApply;
        public int StoryIndex { get; }
        public string Story => R.Column.Story;
        public string Label => R.Column.Label;
        public string Section => R.Column.Section;
        public double Height => R.Column.Height;
        public int CaseNumber => R.NeedsReview ? 0 : (int)R.Case;
        public string CaseText => MainViewModel.CaseNames[CaseNumber];
        public Brush PillBack => R.NeedsReview ? Amber : TintB;
        public Brush PillFore => R.NeedsReview ? AmberText : AccentB;
        public string MajorText => Support(R.MajorBeam);
        public string MinorText => Support(R.MinorBeam);
        public string OffsetText => !R.CanApply ? "–" : R.Auto ? "Auto" : R.TopOffset.ToString("0", CultureInfo.CurrentCulture);
        public string KMajorText => K(R.KMajor);
        public string KMinorText => K(R.KMinor);
        public string CurrentText => (_now.Auto ? "Auto" : $"{_now.OffI:0}/{_now.OffJ:0}") + $"  ·  K {Now(_now.Ow[2])}/{Now(_now.Ow[3])}";
        public string Note => string.Join(" · ", R.Notes);
        public string NoteTip => R.Notes.Count == 0 ? null : string.Join("\n", R.Notes);

        private string Support(double beam) => beam > 0 ? $"Beam {beam:0}" : R.Slab > 0 ? $"Slab {R.Slab:0}" : "–";
        private static string K(double? k) => k.HasValue ? k.Value.ToString("0.000", CultureInfo.CurrentCulture) : "–";
        private static string Now(double? k) => k.HasValue ? k.Value.ToString("0.###", CultureInfo.CurrentCulture) : "auto";

        private static Brush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
        internal static readonly Brush TintB = B("#E3F4F7"), AccentB = B("#1B556E"), Amber = B("#FEF3C7"), AmberText = B("#92600A"), Green = B("#16A34A"), Red = B("#DC2626");
    }

    internal class CaseFilter : INotifyPropertyChanged
    {
        private readonly Action _changed;
        private bool _checked;
        private int _count;
        public CaseFilter(int number, string title, string rule, Action changed) { Number = number; Title = title; Rule = rule; _changed = changed; }
        public int Number { get; }
        public string Title { get; }
        public string Rule { get; }
        public int Count { set { _count = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CountText))); } }
        public string CountText => "   " + _count;
        public bool IsChecked { get => _checked; set { if (_checked == value) return; _checked = value; if (value) _changed(); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal class MainViewModel : INotifyPropertyChanged
    {
        private const string AllStories = "All stories";
        public static readonly string[] CaseNames = { "Review", "1  Slab", "2  Beam + slab", "3  Beams differ", "4  Beams equal" };

        internal readonly EtabsModel Model;
        private List<Row> _rows = new List<Row>();
        private bool _scopeSelection, _canRestore;
        private int _filter = -1;
        private string _story = AllStories, _rzText = "0", _status;
        private Brush _statusBrush;

        public MainViewModel(EtabsModel model)
        {
            Model = model;
            Cases = new List<CaseFilter>();
            void Add(int n, string title, string rule) => Cases.Add(new CaseFilter(n, title, rule, () => { _filter = n; Refresh(); }));
            Add(-1, "All", "Every column in the scope above");
            Add(1, "1  Slab both ways", "End-J = slab thickness");
            Add(2, "2  Beam one way, slab the other", "Offsets 0, K = (H − depth) ÷ H each way");
            Add(3, "3  Beams of different depth", "Offsets 0, K = (H − depth) ÷ H each way");
            Add(4, "4  Beams of equal depth", "Automatic from Connectivity");
            Add(0, "Review", "Not ticked: read the note first");
            Cases[0].IsChecked = true;
            Model.Read();
            StoryItems = new[] { AllStories }.Concat(Model.Stories.Where(s => Model.Columns.Any(c => c.Story == s))).ToList();
            Solve();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        public List<CaseFilter> Cases { get; }
        public List<string> StoryItems { get; }
        public string ModelTitle => Model.ModelTitle;
        public string CodeText => Model.Code;
        public ICollectionView RowsView { get; private set; }
        public bool ScopeAll { get => !_scopeSelection; set { if (value && _scopeSelection) { _scopeSelection = false; Refresh(); } } }
        public bool ScopeSelection { get => _scopeSelection; set { if (value && !_scopeSelection) { _scopeSelection = true; Refresh(); } } }
        private int SelectedColumns => Model.Columns.Count(c => Model.Selected.Contains(c.Name));
        public bool HasSelection => SelectedColumns > 0;
        public string SelectionHint => HasSelection ? $"   {SelectedColumns}" : "   none";
        public string Story { get => _story; set { if (value == null || value == _story) return; _story = value; Refresh(); } }
        public string SkippedText => $"{Model.SkippedColumns} column(s) not under concrete frame design are left out.";
        public Visibility SkippedVisibility => Model.SkippedColumns > 0 ? Visibility.Visible : Visibility.Collapsed;
        public string RigidZoneText { get => _rzText; set { _rzText = value; _status = null; if (RigidZone.HasValue) Solve(); else RaiseAll(); } }
        private double? RigidZone => double.TryParse((_rzText ?? "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) && v >= 0 && v <= 1 ? v : (double?)null;

        private bool InScope(Row r) => (!_scopeSelection || Model.Selected.Contains(r.R.Column.Name)) && (_story == AllStories || r.Story == _story);
        private bool Visible(Row r) => InScope(r) && (_filter == -1 || r.CaseNumber == _filter);

        /// <summary>Ticked columns in the chosen scope. The case filter only changes what the table shows.</summary>
        internal List<ColumnResult> Ticked => _rows.Where(r => r.IsChecked && InScope(r)).Select(r => r.R).ToList();

        public string FoundText => $"   {_rows.Count(Visible)} shown of {_rows.Count} columns";
        public Visibility EmptyVisibility => _rows.Any(Visible) ? Visibility.Collapsed : Visibility.Visible;
        public string RunButtonText { get { int n = Ticked.Count; return $"Apply to {n} column{(n == 1 ? "" : "s")}"; } }
        public bool CanRun => Ticked.Count > 0 && RigidZone.HasValue && Model.CodeSupported;
        public bool CanRestore => _canRestore;

        public string SummaryText
        {
            get
            {
                if (!Model.CodeSupported) return $"K factors can be written for ACI 318-08/14/19 only. This model uses {Model.Code}.";
                if (!RigidZone.HasValue) return "The rigid-zone factor must be a number from 0 to 1.";
                if (_status != null) return _status;
                int review = _rows.Count(r => InScope(r) && r.CaseNumber == 0);
                return (review > 0 ? $"{review} column(s) need review. " : "") + (Model.IsLocked ? "The model is locked: applying will unlock it and delete the analysis results." : "Ready.");
            }
        }
        public Brush SummaryBrush => !Model.CodeSupported || !RigidZone.HasValue ? Row.Red : _status != null ? _statusBrush : Model.IsLocked ? Row.AmberText : Row.Green;

        internal void SetStatus(string text, bool ok) { _status = text; _statusBrush = ok ? Row.Green : Row.Red; RaiseAll(); }

        /// <summary>Recomputes every column; ticks the user changed are kept.</summary>
        internal void Solve()
        {
            var old = _rows.ToDictionary(r => r.R.Column.Name, r => r.IsChecked);
            _rows = Model.Columns.Select(c =>
            {
                var row = new Row(Engine.Solve(c, Model.Beams, Model.Slabs, RigidZone ?? 0), Model.States[c.Name], Model.Stories.IndexOf(c.Story), TickChanged);
                if (old.TryGetValue(c.Name, out bool was)) row.Set(was);
                return row;
            }).OrderBy(r => r.StoryIndex).ThenBy(r => r.Label.Length).ThenBy(r => r.Label).ToList();
            _canRestore = Backup.Latest(Model.ModelPath) != null;
            RowsView = new ListCollectionView(_rows) { Filter = o => Visible((Row)o) };
            Count(); RaiseAll();
        }

        private void TickChanged() { _status = null; RaiseAll(); }
        private void Refresh() { _status = null; if (RowsView == null) return; RowsView.Refresh(); Count(); RaiseAll(); }
        private void Count() { foreach (var c in Cases) c.Count = _rows.Count(r => InScope(r) && (c.Number == -1 || r.CaseNumber == c.Number)); }
        internal void TickVisible(bool on) { foreach (var r in _rows.Where(Visible)) r.Set(on); TickChanged(); }
    }

    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;

        internal MainWindow(EtabsModel model)
        {
            InitializeComponent();
            Width = Math.Min(Width, SystemParameters.WorkArea.Width); Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            Icon = Logo(32); HeaderLogo.Source = Logo(128);
            DataContext = _vm = new MainViewModel(model);
        }

        private static BitmapSource Logo(int size)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"EzFlowEtabs.Resources.logo_{size}.png"))
                return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e) => _vm.TickVisible(true);
        private void SelectNone_Click(object sender, RoutedEventArgs e) => _vm.TickVisible(false);

        private bool ConfirmUnlock() => !_vm.Model.IsLocked || MessageBox.Show(this,
            "The model is locked. ETABS must unlock it to change end offsets, and that deletes the analysis and design results.\n\nUnlock the model and continue?",
            "EzFlow", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

        private void Run_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmUnlock()) return;
            Do(() => _vm.Model.Apply(_vm.Ticked), "updated. Save the model in ETABS, then run the analysis and design again.");
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            var file = Backup.Latest(_vm.Model.ModelPath);
            if (file == null || !ConfirmUnlock()) return;
            Do(() => { var rep = _vm.Model.Restore(file); Backup.MarkRestored(file); return rep; }, "put back to the values before the last run.");
        }

        private void Do(Func<ApplyReport> job, string done)
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var rep = job();
                _vm.Solve();
                _vm.SetStatus($"{rep.Done} column(s) {done}" + (rep.Failed.Count > 0 ? $"  {rep.Failed.Count} failed: {string.Join(", ", rep.Failed.Take(8))}" : ""), rep.Failed.Count == 0);
            }
            catch (Exception ex) { _vm.Solve(); _vm.SetStatus(ex.Message, false); }
            finally { Mouse.OverrideCursor = null; }
        }
    }
}

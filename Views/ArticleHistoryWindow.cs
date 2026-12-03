using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MyNewsFeeder.Models;
using MyNewsFeeder.Services;
using MyNewsFeeder.ViewModels;

namespace MyNewsFeeder.Views
{
    public partial class ArticleHistoryWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private readonly ArticleHistoryStore _store;
        private CancellationTokenSource _request;
        private SearchFilters _appliedFilters;
        private int _page;
        private bool _hasNextPage;
        private bool _updatingFilters;
        private string _submittedQuery = string.Empty;

        private sealed record SearchFilters(string Text, string FeedUrl, DateTime? FromDate, DateTime? ToDate);

        internal ArticleHistoryWindow(MainViewModel viewModel, ArticleHistoryStore store)
        {
            _viewModel = viewModel;
            _store = store;
            InitializeComponent();
            DatePickerDisplay.ApplyTo(FromDate);
            DatePickerDisplay.ApplyTo(ToDate);
            WindowThemeHelper.Prepare(this);
            Loaded += HistoryWindow_Loaded;
        }

        private async void HistoryWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= HistoryWindow_Loaded;
            QueryBox.Focus();
            await ApplyFiltersAsync(updateFeeds: true);
        }

        protected override void OnClosed(EventArgs e)
        {
            _request?.Cancel();
            _request = null;
            base.OnClosed(e);
        }

        private async Task ApplyFiltersAsync(bool updateFeeds = false)
        {
            var filters = new SearchFilters(_submittedQuery, (FeedFilter.SelectedItem as HistoryFeed)?.Url,
                FromDate.SelectedDate, ToDate.SelectedDate);
            if (filters.FromDate.HasValue && filters.ToDate.HasValue && filters.FromDate.Value > filters.ToDate.Value)
            {
                _request?.Cancel();
                _request = null;
                PreviousButton.IsEnabled = NextButton.IsEnabled = false;
                StatusText.Text = "Choose an end date on or after the start date.";
                return;
            }

            await LoadPageAsync(filters, 0, updateFeeds);
        }

        private async Task LoadPageAsync(SearchFilters filters, int page, bool updateFeeds = false)
        {
            _request?.Cancel();
            using var request = new CancellationTokenSource();
            _request = request;
            StatusText.Text = "Searching article history…";
            PreviousButton.IsEnabled = NextButton.IsEnabled = false;

            try
            {
                var result = await _store.SearchAsync(filters.Text, filters.FeedUrl, filters.FromDate, filters.ToDate,
                    (long)page * ArticleHistoryStore.PageSize, request.Token);
                if (updateFeeds)
                {
                    var availableFeeds = await _store.GetFeedsAsync(request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    var feeds = availableFeeds.Prepend(new HistoryFeed(null, "All feeds")).ToList();
                    var selected = feeds.FirstOrDefault(feed => feed.Url == filters.FeedUrl);
                    if (selected == null && filters.FeedUrl != null)
                    {
                        selected = FeedFilter.SelectedItem as HistoryFeed;
                        if (selected != null) feeds.Add(selected);
                    }
                    _updatingFilters = true;
                    try
                    {
                        FeedFilter.ItemsSource = feeds;
                        FeedFilter.SelectedItem = selected ?? feeds[0];
                    }
                    finally
                    {
                        _updatingFilters = false;
                    }
                }

                request.Token.ThrowIfCancellationRequested();
                _appliedFilters = filters;
                _page = page;
                _hasNextPage = result.HasNextPage;
                ResultsGrid.ItemsSource = result.Hits;
                StatusText.Text = result.Hits.Count > 0
                    ? $"Page {page + 1} · {result.Hits.Count} articles"
                    : _viewModel.HistoryRetentionDays == 0
                        ? "No matching articles. History recording is off in Settings."
                        : "No matching articles. History is collected when feeds are refreshed.";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (_request == request) StatusText.Text = "Unable to read article history. " + ex.Message;
            }
            finally
            {
                if (_request == request)
                {
                    _request = null;
                    PreviousButton.IsEnabled = _page > 0;
                    NextButton.IsEnabled = _hasNextPage;
                }
            }
        }

        private Task SubmitQueryAsync()
        {
            _submittedQuery = QueryBox.Text.Trim();
            return ApplyFiltersAsync(updateFeeds: true);
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await SubmitQueryAsync();

        private async void QueryBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || !SearchButton.IsEnabled) return;
            e.Handled = true;
            await SubmitQueryAsync();
        }

        private async void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            SearchButton.IsEnabled = !string.IsNullOrWhiteSpace(QueryBox.Text);
            if (!_updatingFilters && !SearchButton.IsEnabled && _submittedQuery.Length > 0)
            {
                _submittedQuery = string.Empty;
                await ApplyFiltersAsync();
            }
        }

        private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded && !_updatingFilters) await ApplyFiltersAsync();
        }

        private async void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _submittedQuery = string.Empty;
            _updatingFilters = true;
            try
            {
                QueryBox.Clear();
                FeedFilter.SelectedIndex = 0;
                FromDate.SelectedDate = ToDate.SelectedDate = null;
            }
            finally
            {
                _updatingFilters = false;
            }
            await ApplyFiltersAsync(updateFeeds: true);
        }

        private async void Previous_Click(object sender, RoutedEventArgs e)
        {
            if (_page > 0) await LoadPageAsync(_appliedFilters, _page - 1);
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_hasNextPage) await LoadPageAsync(_appliedFilters, _page + 1);
        }

        private FeedItem SelectedArticle => (ResultsGrid.SelectedItem as HistoryHit)?.Article;

        private void ResultsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();

        private void UpdateActions()
        {
            var item = SelectedArticle;
            _viewModel.ApplyStoredStateToExternalItem(item);
            OpenButton.IsEnabled = item != null;
            PinButton.IsEnabled = ReadLaterButton.IsEnabled = ArchiveButton.IsEnabled = !string.IsNullOrWhiteSpace(item?.Link);
            PinButton.Content = item?.IsPinned == true ? "Unpin" : "Pin";
            ReadLaterButton.Content = item?.IsReadLater == true ? "Remove from Read Later" : "Read Later";
            ArchiveButton.Content = item?.IsArchived == true ? "Unarchive" : "Archive";
        }

        private void RunAction(ICommand command, FeedItem article)
        {
            if (article != null && command.CanExecute(article)) command.Execute(article);
            UpdateActions();
        }

        private void Open_Click(object sender, RoutedEventArgs e) => RunAction(_viewModel.OpenArticleInWindowCommand, SelectedArticle);
        private void Pin_Click(object sender, RoutedEventArgs e) => RunAction(_viewModel.PinArticleCommand, SelectedArticle);
        private void ReadLater_Click(object sender, RoutedEventArgs e) => RunAction(_viewModel.ReadLaterArticleCommand, SelectedArticle);
        private void Archive_Click(object sender, RoutedEventArgs e) => RunAction(_viewModel.ArchiveArticleCommand, SelectedArticle);

        private void ResultsGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(ResultsGrid, source) is DataGridRow { Item: HistoryHit hit })
            {
                e.Handled = true;
                RunAction(_viewModel.OpenArticleInWindowCommand, hit.Article);
            }
        }

        private void ResultsGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || SelectedArticle == null) return;
            e.Handled = true;
            RunAction(_viewModel.OpenArticleInWindowCommand, SelectedArticle);
        }
    }
}
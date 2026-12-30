using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationTitleGrid
{
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Parameter] public IReadOnlyList<IdentificationTitleRow> Rows { get; set; } = [];
    [Parameter] public string? MediaType { get; set; }
    [Parameter] public EventCallback<string> OnEditItem { get; set; }
    [Parameter] public EventCallback<string> OnEditChapters { get; set; }
    [Parameter] public EventCallback<string> OnEditAudio { get; set; }
    [Parameter] public EventCallback<string> OnEditSubtitles { get; set; }
    private int[] lengths = [];
    private int[] range = [0, 0];
    private string search = "";
    private int version;
    private bool hasSort;
    private static readonly QueryParameterNameOptions QueryNames = new("identification-");
    private IQueryable<IdentificationTitleRow> FilteredRows => IdentificationPresentation.Filter(Rows, search,
        lengths.Length > 1 && range[0] > 0 ? lengths[range[0]] : null,
        lengths.Length > 1 && range[1] < lengths.Length - 1 ? lengths[range[1]] : null).AsQueryable();
    private static readonly GridSort<IdentificationTitleRow> SizeSort = GridSort<IdentificationTitleRow>.ByAscending(r => IdentificationPresentation.Bytes(r));
    private static readonly GridSort<IdentificationTitleRow> DurationSort = GridSort<IdentificationTitleRow>.ByAscending(r => IdentificationPresentation.Seconds(r));
    private static readonly GridSort<IdentificationTitleRow> SegmentSort = GridSort<IdentificationTitleRow>.ByAscending(r => IdentificationPresentation.Number(r.SegmentMap));
    private static readonly GridSort<IdentificationTitleRow> SourceSort = GridSort<IdentificationTitleRow>.ByAscending(r => IdentificationPresentation.Number(r.Source));
    private static readonly GridSort<IdentificationTitleRow> NameSort = GridSort<IdentificationTitleRow>.ByAscending(r => r.Fields.Title);
    protected override void OnInitialized() =>
        hasSort = new Uri(Navigation.Uri).Query.Contains($"{QueryNames.Sort}=", StringComparison.Ordinal);
    protected override void OnParametersSet()
    {
        var updated = Rows.Select(IdentificationPresentation.Seconds).Where(s => s.HasValue).Select(s => (int)s!.Value).Distinct().Order().ToArray();
        if (!updated.SequenceEqual(lengths))
        {
            lengths = updated;
            range = [0, Math.Max(0, lengths.Length - 1)];
        }
    }
    private void ChangeRange(int[] value) => range = value;
    private void ChangeSearch(string value) => search = value;
    private async Task SortColumnAsync(ColumnBase<IdentificationTitleRow> column)
    {
        hasSort = true;
        await column.Grid.SortByColumnAsync(column);
    }
    private void ResetSort()
    {
        var uri = Navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            [QueryNames.Sort] = null,
            [QueryNames.Direction] = null
        });
        Navigation.NavigateTo(uri, replace: true);
        version++;
        hasSort = false;
    }
}

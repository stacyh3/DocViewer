using DocViewer.Domain;

namespace DocViewer.Client.Services;

/// <summary>
/// Singleton that holds the currently selected document.
/// Components that render the PDF viewer subscribe to StateChanged.
/// </summary>
public class ViewerStateService
{
    public DocumentItem? SelectedDocument { get; private set; }

    public event Action? StateChanged;

    public void SelectDocument(DocumentItem document)
    {
        SelectedDocument = document;
        StateChanged?.Invoke();
    }
}

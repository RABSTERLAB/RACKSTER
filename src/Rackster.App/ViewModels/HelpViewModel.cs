namespace Rackster.App.ViewModels;

/// <summary>
/// The in-app HELP page: a user guide to every page, card and setting -
/// how things work and how to change them. Static content; the view does
/// the talking.
/// </summary>
public sealed class HelpViewModel : PageViewModelBase
{
    public HelpViewModel()
    {
        Message = "Guide · every page, card and setting explained · everything applies live";
    }

    public override string Title => "HELP";

    public override string Subtitle => "HOW RACKSTER WORKS · HOW TO CHANGE IT";
}
namespace App.Ui.Logic;

public enum Section { Home, Library, Friends, Downloads, Settings }

/// <summary>The sections in the top bar, and which one is open. Only sections that have something to show are offered.</summary>
public sealed class SectionBar
{
    public IReadOnlyList<Section> Sections { get; private set; } = [Section.Home, Section.Library, Section.Downloads, Section.Settings];
    public Section Current { get; private set; } = Section.Home;
    public int Index => Math.Max(0, Sections.ToList().IndexOf(Current));

    /// <summary>Friends are offered when a store has them, downloads when a store can install.</summary>
    public void Offer(bool friends, bool downloads)
    {
        Sections = [.. new[] { Section.Home, Section.Library, Section.Friends, Section.Downloads, Section.Settings }
            .Where(s => (s != Section.Friends || friends) && (s != Section.Downloads || downloads))];
        if (!Sections.Contains(Current)) Current = Section.Home;
    }

    /// <returns>False at either end of the bar.</returns>
    public bool Move(int delta)
    {
        var next = Math.Clamp(Index + Math.Sign(delta), 0, Sections.Count - 1);
        if (next == Index) return false;
        Current = Sections[next];
        return true;
    }

    public bool Open(Section section)
    {
        if (section == Current || !Sections.Contains(section)) return false;
        Current = section;
        return true;
    }

    public static string NameOf(Section section) => section.ToString();
}

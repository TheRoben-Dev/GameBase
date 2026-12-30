namespace App.Ui.Logic;

/// <summary>Where the UI finds the Host and its data when nobody tells it. The Host passes both when it starts the UI.</summary>
public static class UiEnvironment
{
    /// <summary>The product name, which the build writes into the UI's assembly. It is set once, in Directory.Build.props.</summary>
    public static string ProductOf(System.Reflection.Assembly assembly) =>
        assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ProductName")?.Value
        ?? assembly.GetName().Name ?? "";

    public static string DefaultPipe(string product) => $"{product}.host";

    /// <summary>The same rule as the Host's: {PRODUCT}_HOME, or the product's folder in the user's local application data.</summary>
    public static string DataFolder(string product)
    {
        var overridden = Environment.GetEnvironmentVariable(product.ToUpperInvariant() + "_HOME");
        if (!string.IsNullOrWhiteSpace(overridden)) return Path.GetFullPath(overridden);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), product);
    }

    /// <summary>The value after a named option, such as "--pipe NAME". Null when the option is missing or has no value.</summary>
    public static string? Option(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i < args.Count - 1; i++)
            if (args[i] == name && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) return args[i + 1];
        return null;
    }
}

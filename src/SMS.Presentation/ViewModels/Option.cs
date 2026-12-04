namespace SMS.Presentation.ViewModels;

/// <summary>An item for a ComboBox: a value plus its localized label.</summary>
public sealed record Option<T>(T Value, string Label);

namespace AIRealty.Application.Abstractions;

/// <summary>Stable identity shared by every adapter capability implemented by one source.</summary>
public interface ISourceAdapterDescriptor
{
    string Key { get; }
    string DisplayName { get; }
}

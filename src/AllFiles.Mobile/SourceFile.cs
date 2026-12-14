namespace AllFiles.Mobile;

/// <summary>A file of another app, which is only read when it is needed.</summary>
public sealed record SourceFile(string Name, Func<Task<Stream>> Open);

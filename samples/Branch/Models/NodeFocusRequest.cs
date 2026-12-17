namespace Branch.Models;

/// <summary>A request to focus one node's title box after it has entered the visual tree.</summary>
public sealed record NodeFocusRequest(OutlineNode Node, bool SelectAll);

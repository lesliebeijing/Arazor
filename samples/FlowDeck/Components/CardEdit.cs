namespace FlowDeck.Components;

/// <summary>What the card editor closes with: the card as it was written there, or that the card is to be deleted.</summary>
public sealed record CardEdit(string Title, string Notes, bool Delete = false);

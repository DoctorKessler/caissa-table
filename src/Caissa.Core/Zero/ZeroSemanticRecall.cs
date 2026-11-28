namespace Caissa.Core.Zero;

/// <summary>Selected player statements and general reference passages, never current-board evidence.</summary>
public sealed record ZeroSemanticRecall(
    IReadOnlyList<ZeroConversationTurn> PlayerStatements,
    IReadOnlyList<ZeroChessKnowledgePassage> ChessPassages);

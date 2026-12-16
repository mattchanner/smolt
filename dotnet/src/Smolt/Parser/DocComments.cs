using Smolt.Ast;

namespace Smolt.Parser;

/// <summary>
/// Gives functions, classes, methods and the lambdas a 'let' holds the '//' comment lines
/// directly above them as their documentation, which help() shows when the script runs.
/// A blank line or code in between means a comment isn't the documentation, as in the editor.
/// </summary>
public static class DocComments
{
    public static void Attach(IEnumerable<Stmt> statements, IReadOnlyList<Comment> comments)
    {
        if (comments.Count == 0)
            return;

        Dictionary<int, Comment> ownLine = [];
        foreach (Comment comment in comments)
        {
            if (comment.OwnLine)
                ownLine[comment.EndLine] = comment;
        }
        if (ownLine.Count > 0)
            Walk(statements, ownLine);
    }

    private static void Walk(IEnumerable<Stmt> statements, Dictionary<int, Comment> ownLine)
    {
        foreach (Stmt statement in statements)
        {
            switch (statement)
            {
                case FunctionStmt function:
                    function.Documentation = Above(function.Name.Line, ownLine);
                    Walk(function.Body, ownLine);
                    break;

                case ClassStmt @class:
                    @class.Documentation = Above(@class.Name.Line, ownLine);
                    Walk(@class.Methods, ownLine);
                    break;

                case EnumStmt @enum:
                    @enum.Documentation = Above(@enum.Keyword.Line, ownLine);
                    break;

                case TraitStmt trait:
                    trait.Documentation = Above(trait.Keyword.Line, ownLine);
                    Walk(trait.Methods, ownLine);
                    break;

                case VarStmt { Initializer: LambdaExpression lambda } var:
                    lambda.Documentation = Above(var.Name.Line, ownLine);
                    break;

                case BlockStmt block:
                    Walk(block.Statements, ownLine);
                    break;
            }
        }
    }

    /// <summary>The comments just above a line, without their slashes, or null if there are none.</summary>
    private static string? Above(int line, Dictionary<int, Comment> ownLine) =>
        Comment.DocAbove(line, ownLine);
}

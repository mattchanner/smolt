namespace Smolt.Ast;

public interface IExprVisitor<R>
{
    R VisitAssignment(AssignmentExpr assignment);
    R VisitBinary(BinaryExpr binary);
    R VisitLogical(LogicalExpr logical);
    R VisitGrouping(GroupingExpr grouping);
    R VisitLiteral(LiteralExpr literal);
    R VisitUnary(UnaryExpr unary);
    R VisitVariable(VariableExpr variable);
    R VisitCall(CallExpr call);
    R VisitLambda(LambdaExpression lambda);
    R VisitGet(GetExpr getExpr);
    R VisitSet(SetExpr setExpr);
    R VisitIndex(IndexExpr indexExpr);
    R VisitIndexSet(IndexSetExpr indexSet);
    R VisitThis(ThisExpr thisExpr);
    R VisitSuper(SuperExpr superExpr);
    R VisitSuperSet(SuperSetExpr superSet);
    R VisitList(ListExpr listExpr);
    R VisitMap(MapExpr mapExpr);
    R VisitError(ErrorExpr error);
    R VisitCompoundAssign(CompoundAssignExpr compound);
    R VisitConditional(ConditionalExpr conditional);
    R VisitMatch(MatchExpr match);
    R VisitOptionalChain(OptionalChainExpr chain);
    R VisitSpread(SpreadExpr spread);
    R VisitDestructureAssign(DestructureAssignExpr destructure);
    R VisitDestructuredItem(DestructuredItemExpr item);
    R VisitForElement(ForElement element);
    R VisitIfElement(IfElement element);
    R VisitMapEntryElement(MapEntryElement element);
}

public interface IStmtVisitor<R>
{
    R VisitReturn(ReturnStmt returnStatement);
    R VisitFunction(FunctionStmt function);
    R VisitBreak(BreakStmt breakStmt);
    R VisitContinue(ContinueStmt continueStmt);
    R VisitIfStmt(IfStmt ifStatement);
    R VisitWhile(WhileStmt whileStatement);
    R VisitBlock(BlockStmt block);
    R VisitVar(VarStmt var);
    R VisitExpression(ExpressionStmt expression);
    R VisitClass(ClassStmt @class);
    R VisitField(FieldStmt field);
    R VisitEnum(EnumStmt @enum);
    R VisitTrait(TraitStmt trait);
    R VisitFor(ForStatement forStatement);
    R VisitForIn(ForInStmt forIn);
    R VisitLetPattern(LetPatternStmt letPattern);
    R VisitThrow(ThrowStmt throwStmt);
    R VisitYield(YieldStmt yieldStmt);
    R VisitImport(ImportStmt import);
    R VisitTry(TryStmt tryStmt);
    R VisitMatch(MatchStmt match);
    R VisitUsing(UsingStmt usingStmt);
}

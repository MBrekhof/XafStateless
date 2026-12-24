using System.Collections;
using System.Data.Common;
using DevExpress.Data.Filtering;
using DevExpress.Data.Filtering.Helpers;
using DevExpress.EntityFrameworkCore.Security.Infrastructure;
using DevExpress.ExpressApp;
using DevExpress.ExpressApp.EFCore;
using DevExpress.ExpressApp.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace XafStateless.Module.Services;

/// <summary>
/// Whether the user of <paramref name="security"/> may read a member of a record (CARD-3673) or write the record (CARD-3681),
/// judged by the database. <c>security.CanRead</c> and <c>CanWrite</c> judge a permission's criteria in memory, on a record in
/// the user's own space; since DevExpress 26.1.7 a reference the user may not read is empty there, so criteria that go through
/// it (<c>[Owner.ID] = CurrentUserId()</c>) get the wrong answer, both ways. Here DevExpress's own criteria run as a count on the record's key,
/// with the context's security off for that one query, as its SecuredEFCoreServerExpressionEvaluator does. A count returns
/// no entity, so nothing unsecured enters the space. Anything that cannot be judged is a no. A record of an additional object
/// space (a second DbContext, a tenant's shared data) is judged in that space. One per render or command: it caches.
/// </summary>
sealed class PermissionJudge(EFCoreObjectSpace space, IRequestSecurityStrategy security)
{
    readonly Dictionary<Type, (EFCoreObjectSpace Space, ISelectDataSecurity Permissions)?> owners = [];
    readonly Dictionary<object, Dictionary<string, bool>> judged = new(ReferenceEqualityComparer.Instance);   // a record's own Equals may read blanked values

    /// <summary>True when the user may read <paramref name="member"/> of <paramref name="record"/> (null: the record).</summary>
    public bool MayRead(object record, string? member)
    {
        var type = space.TypesInfo.FindTypeInfo(record.GetType());   // unwraps an EF proxy
        if (Owner(type.Type) is not var (owner, permissions)) return false;
        // DevExpress gives no criteria for a member it does not know (renamed since the snapshot, not public): that is no grant.
        // CanRead says no there, except to an administrator.
        if (member != null && type.FindMember(member) == null) return security.CanRead(owner, record, member);
        // A host's own check may deny more than the criteria say: then both must agree.
        return Judge(owner, type, record, [.. permissions.GetObjectCriteria(type.Type), .. member == null ? [] : permissions.GetMemberCriteria(type.Type, member)]) is { } yes
            ? yes && (IsDevExpressOwn(permissions) || security.CanRead(owner, record, member)) : security.CanRead(owner, record, member);
    }

    /// <summary>True when the user may write <paramref name="record"/> as it is saved: unsaved edits in the space do not count, and
    /// a record not saved yet is a no, unless <paramref name="orNew"/>: then CanWrite decides (for a button; the runtime judges
    /// again after the save).</summary>
    public bool MayWrite(object record, bool orNew = false)
    {
        var type = space.TypesInfo.FindTypeInfo(record.GetType());
        if (security is not ISelectDataSecurityProvider) return security.CanWrite(space, record);   // no criteria to ask for
        if (Owner(type.Type) is not var (owner, permissions)) return false;
        if (orNew && owner.IsNewObject(record)) return security.CanWrite(owner, record);
        if (!IsDevExpressOwn(permissions)) return security.CanWrite(owner, record);
        // The processor does not know administrators or unsecured types: SelectDataSecurity settles those before it asks.
        var data = (SelectDataSecurity)permissions;
        if (!SecurityStrategy.IsSecuredType(type)
            || (data.IsRequestProcessorRegistered(typeof(AdministrativePermissionRequest)) && data.IsGranted(new AdministrativePermissionRequest())))
            return true;
        // ISelectDataSecurity gives criteria for Read and Delete only; DevExpress's own processor gives them for every operation.
        var processor = (PermissionRequestProcessor)data.GetRequestProcessor(typeof(ServerPermissionRequest));
        return Judge(owner, type, record, processor.GetObjectCriteria(type.Type, SecurityOperations.Write)) ?? security.CanWrite(owner, record);
    }

    /// <summary>True when DevExpress's own classes decide from the criteria alone. A host can replace each step between CanRead or
    /// CanWrite and the criteria (the strategy's IsGranted, the permissions object, either processor) and decide more there than
    /// the criteria say; DevExpress compares exact types for the same reason (SecurityPermissionProcessor).</summary>
    bool IsDevExpressOwn(ISelectDataSecurity permissions)
    {
        return ((Func<IPermissionRequest, bool>)security.IsGranted).Method.DeclaringType == typeof(SecurityStrategy)
            && permissions.GetType() == typeof(SelectDataSecurity)
            && Processor(typeof(PermissionRequest)) == typeof(PermissionRequestProcessorWrapper)
            && Processor(typeof(ServerPermissionRequest)) is { } server
            && (server == typeof(PermissionRequestProcessor) || server == typeof(PermissionRequestProcessorLogger));

        Type? Processor(Type request) =>
            permissions is SelectDataSecurity data && data.IsRequestProcessorRegistered(request) ? data.GetRequestProcessor(request).GetType() : null;
    }

    /// <summary>Null: no criteria, so the answer does not depend on the record (or a host's own processor decides).</summary>
    bool? Judge(EFCoreObjectSpace owner, DevExpress.ExpressApp.DC.ITypeInfo type, object record, IEnumerable<string> all)
    {
        string[] criteria = [.. all.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct()];
        if (criteria.Length == 0) return null;
        if (!judged.TryGetValue(record, out var answers)) judged[record] = answers = [];
        var key = string.Join('\n', criteria);
        return answers.TryGetValue(key, out var yes) ? yes : answers[key] = Fits(owner, type, record, criteria);
    }

    /// <summary>True when DevExpress blanked this member of <paramref name="record"/> in the space (a reference: once read).
    /// The value found there is then not the real one.</summary>
    public static bool Blanked(object record, string? member) =>
        member != null && record is ISecuredObject secured && secured.SecuredKeyValuePairs.ContainsKey(member);

    /// <summary>True when the space shows of <paramref name="record"/> exactly what the user may read, so that text made by its
    /// own code (a calculated member) gives nothing away and shows no blank for a value they may see. DevExpress judges what
    /// to blank in memory as well, and never blanks a foreign key, an alternate key or a complex property. A blanked column
    /// is in SecuredKeyValuePairs (its value says nothing: a denied 0 looks blank); a denied reference must be null, a denied
    /// collection empty. Every member of EF's model counts, also those XAF calls a list or a key; not the primary key. Only
    /// this record: code that walks on to another one is not covered.</summary>
    public bool ShowsOnlyReadable(object record)
    {
        if (Owner(space.TypesInfo.FindTypeInfo(record.GetType()).Type)?.Space.DbContext.Model.FindRuntimeEntityType(record.GetType()) is not { } entity) return false;
        return entity.GetProperties().Where(p => !p.IsShadowProperty() && !p.IsPrimaryKey()).All(p => MayRead(record, p.Name) != Blanked(record, p.Name))
            && entity.GetComplexProperties().All(p => MayRead(record, p.Name))
            && entity.GetNavigations().Concat<INavigationBase>(entity.GetSkipNavigations()).Where(n => !n.IsShadowProperty())
                .All(n => MayRead(record, n.Name) ? !Blanked(record, n.Name)   // one the text did not read is not recorded, and does not matter
                    : IsEmpty(n.PropertyInfo is { GetMethod: not null } p ? p.GetValue(record) : n.FieldInfo?.GetValue(record), n.IsCollection));

        static bool IsEmpty(object? value, bool collection) => value == null || (collection && !((IEnumerable)value).Cast<object>().Any());
    }

    /// <summary>The object space that holds <paramref name="type"/> itself and the user's permissions there; null: not a secured
    /// EF Core space, or a strategy without permissions to ask.</summary>
    (EFCoreObjectSpace Space, ISelectDataSecurity Permissions)? Owner(Type type)
    {
        if (owners.TryGetValue(type, out var owner)) return owner;
        var holder = space.IsKnownType(type, false) ? space : space.AdditionalObjectSpaces.FirstOrDefault(s => s.IsKnownType(type));
        return owners[type] = holder is EFCoreObjectSpace { IsDisposed: false, DbContext: not null } ef and ISecuredObjectSpace && security is ISelectDataSecurityProvider provider
            ? (ef, provider.CreateSelectDataSecurity(ef)) : null;
    }

    /// <summary>True when <paramref name="space"/> applies its user's permissions. The class alone does not tell: in a host with XAF
    /// security the non-secured spaces are SecuredEFCoreObjectSpaces too, with the security of their context switched off.</summary>
    public static bool IsSecured(IObjectSpace space) => space is ISecuredObjectSpace
        && (space is not EFCoreObjectSpace { DbContext: { } ctx }
            || ((IInfrastructure<IServiceProvider>)ctx).Instance.GetService(typeof(ISecurityEnabledOption)) is not ISecurityEnabledOption { EnableSecurity: false });

    /// <summary>True when a caller must show Write access: they come with a secured space, or with a strategy, whose permissions then
    /// decide also when their space checks nothing.</summary>
    public static bool NeedsJudging(WorkflowCaller c) => c.Secured is ISecuredObjectSpace && (c.Security != null || IsSecured(c.Secured));

    static bool Fits(EFCoreObjectSpace space, DevExpress.ExpressApp.DC.ITypeInfo type, object record, string[] criteria)
    {
        // Not DbContext.GetService<T>(): that throws when the context is not a secured one.
        if (((IInfrastructure<IServiceProvider>)space.DbContext).Instance.GetService(typeof(ISecurityEnabledOption)) is not ISecurityEnabledOption option)
            return false;
        if (type.KeyMembers.Count == 0) return false;   // without a key the count would judge any record
        var enabled = option.EnableSecurity;
        try
        {
            // Single: a text with several criteria (a; b) cannot be judged, as in CriteriaOperator.Parse.
            var filter = CriteriaOperator.And([.. type.KeyMembers.Select(k => new BinaryOperator(k.Name, k.GetValue(record))),
                .. criteria.Select(c => CriteriaParser.Parse(new Lexer(space, c), out _).Single())]);
            option.EnableSecurity = false;
            return space.GetObjectsCount(type.Type, filter) > 0;
        }
        // Criteria with no SQL form (an unmapped member, a function without a translation; the error type varies). DevExpress
        // judges those in memory, which is what cannot be trusted here. A database failure (EF wraps a transient one) goes
        // through, so that the caller tries again. An exhausted connection pool cannot be told apart: it masks.
        catch (Exception e) when (!FromDatabase(e)) { return false; }
        finally { option.EnableSecurity = enabled; }
    }

    /// <summary>Reads a permission's criteria without loading anything. A fixed record in them (<c>[Buyer] = ##EFObject#...#</c>, what
    /// XAF's criteria editor writes) becomes a stand-in that holds only the key: EF compares references by key. DevExpress loads
    /// it as the user, so one they may not read is null and the comparison wrong; loading it unsecured would leave it in the
    /// user's space.</summary>
    sealed class Lexer(EFCoreObjectSpace space, string criteria) : CriteriaLexer(criteria)
    {
        protected override object ExtractUserValue(string tag, string data)
        {
            if (tag != "EFObject") return base.ExtractUserValue(tag, data);
            ObjectHandleHelper.ParseObjectHandle(space.TypesInfo, data, out var type, out var key);
            var standIn = Activator.CreateInstance(type, nonPublic: true)!;
            space.TypesInfo.FindTypeInfo(type).KeyMember.SetValue(standIn, space.GetObjectKey(type, key));
            return standIn;
        }
    }

    /// <summary>A failure of the database that a later try may not have. Not a value the criteria cannot take (a text that is no
    /// number, a division by zero): that fails every time, so it is criteria that cannot be judged.</summary>
    internal static bool FromDatabase(Exception? e) =>
        e is not (null or SqlException { Number: 220 or 232 or 241 or 242 or 245 or 248 or 517 or 535 or 3623 or 8114 or 8115 or 8134 })
        && (e is DbException or TimeoutException or OperationCanceledException || FromDatabase(e.InnerException));
}

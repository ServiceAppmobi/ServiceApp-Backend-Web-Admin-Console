using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using ServiceApp.WebPortal.Api.Security;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class DynamicsCrmManagerMembershipQueryTests
{
    [Fact]
    public void Query_is_scoped_to_the_selected_account_and_verified_contact()
    {
        var contactId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        var query = DynamicsCrmManagerMembershipQuery.BuildMembershipQuery(contactId, accountId);

        Assert.Equal("account", query.EntityName);
        Assert.Equal(1, query.TopCount);
        Assert.False(query.ColumnSet.AllColumns);
        Assert.Contains(query.Criteria.Conditions, condition =>
            condition.AttributeName == "accountid" &&
            condition.Operator == ConditionOperator.Equal &&
            condition.Values.Count == 1 &&
            Equals(condition.Values[0], accountId));

        var managerFilter = Assert.Single(query.Criteria.Filters);
        Assert.Equal(LogicalOperator.Or, managerFilter.FilterOperator);
        Assert.Equal(10, managerFilter.Conditions.Count);
        Assert.All(managerFilter.Conditions, condition =>
        {
            Assert.Equal(ConditionOperator.Equal, condition.Operator);
            Assert.Equal(contactId, condition.Values[0]);
        });
    }

    [Fact]
    public void Manager_lookup_contract_matches_the_verified_legacy_account_fields()
    {
        Assert.Equal(
            new[]
            {
                "new_kontaktpodstawowy",
                "new_iczlonekzarzadu",
                "new_iiczonekzarzdu",
                "new_iiiczonekzarzdu",
                "new_ivczonekzarzdu",
                "new_vczonekzarzdu",
                "new_viczonekzarzdu",
                "new_viiczonekzarzdu",
                "new_viiiczonekzarzdu",
                "new_ixczonekzarzdu"
            },
            DynamicsCrmManagerMembershipQuery.ManagerContactLookupAttributes);
    }

    [Fact]
    public void Manager_account_directory_query_returns_only_account_ids_and_checks_all_ten_roles()
    {
        var contactId = Guid.NewGuid();

        var query = DynamicsCrmManagerMembershipQuery.BuildManagerAccountsQuery(contactId);

        Assert.Equal("account", query.EntityName);
        Assert.Equal(new[] { "accountid" }, query.ColumnSet.Columns);
        Assert.Equal(5000, query.PageInfo.Count);
        Assert.Equal(1, query.PageInfo.PageNumber);
        var managerFilter = Assert.Single(query.Criteria.Filters);
        Assert.Equal(LogicalOperator.Or, managerFilter.FilterOperator);
        Assert.Equal(10, managerFilter.Conditions.Count);
        Assert.All(managerFilter.Conditions, condition =>
        {
            Assert.Equal(ConditionOperator.Equal, condition.Operator);
            Assert.Equal(contactId, condition.Values[0]);
        });
    }

    [Fact]
    public void Manager_account_directory_reads_all_pages_and_propagates_paging_cookie()
    {
        var query = DynamicsCrmManagerMembershipQuery.BuildManagerAccountsQuery(Guid.NewGuid());
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var calls = 0;

        var result = DynamicsCrmManagerMembershipQuery.ReadAllManagerAccountIds(query, currentQuery =>
        {
            calls++;
            if (calls == 1)
            {
                Assert.Equal(1, currentQuery.PageInfo.PageNumber);
                Assert.Null(currentQuery.PageInfo.PagingCookie);
                return CreatePage(true, "crm-page-cookie", CreateAccountRow(firstId));
            }

            Assert.Equal(2, currentQuery.PageInfo.PageNumber);
            Assert.Equal("crm-page-cookie", currentQuery.PageInfo.PagingCookie);
            return CreatePage(false, null, CreateAccountRow(secondId));
        });

        Assert.Equal(2, calls);
        Assert.Equal(new[] { firstId, secondId }, result);
    }

    [Fact]
    public void Manager_account_directory_deduplicates_ids_and_ignores_rows_without_account_id()
    {
        var query = DynamicsCrmManagerMembershipQuery.BuildManagerAccountsQuery(Guid.NewGuid());
        var id = Guid.NewGuid();
        var missingId = new Entity("account");
        var explicitEmptyId = new Entity("account");
        explicitEmptyId["accountid"] = Guid.Empty;

        var result = DynamicsCrmManagerMembershipQuery.ReadAllManagerAccountIds(
            query,
            _ => CreatePage(false, null,
                CreateAccountRow(id),
                CreateAccountRow(id),
                missingId,
                explicitEmptyId));

        Assert.Equal(new[] { id }, result);
    }

    [Fact]
    public void Manager_account_directory_does_not_call_CRM_when_cancelled()
    {
        var query = DynamicsCrmManagerMembershipQuery.BuildManagerAccountsQuery(Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var calls = 0;

        Assert.Throws<OperationCanceledException>(() =>
            DynamicsCrmManagerMembershipQuery.ReadAllManagerAccountIds(
                query,
                _ =>
                {
                    calls++;
                    return CreatePage(false, null);
                },
                cancellation.Token));

        Assert.Equal(0, calls);
    }

    [Fact]
    public void Manager_account_directory_rejects_queries_that_do_not_select_account_id()
    {
        var query = new QueryExpression("account") { ColumnSet = new ColumnSet("name") };

        Assert.Throws<ArgumentException>(() =>
            DynamicsCrmManagerMembershipQuery.ReadAllManagerAccountIds(
                query,
                _ => CreatePage(false, null)));
    }

    private static Entity CreateAccountRow(Guid id)\n    {\n        var entity = new Entity("account") { Id = id };\n        entity["accountid"] = id;\n        return entity;\n    }\n\n    private static EntityCollection CreatePage(bool moreRecords, string? pagingCookie, params Entity[] entities)
    {
        var page = new EntityCollection
        {
            MoreRecords = moreRecords,
            PagingCookie = pagingCookie
        };
        foreach (var entity in entities)
            page.Entities.Add(entity);
        return page;
    }

    [Fact]
    public void Manager_account_directory_query_rejects_empty_contact()
    {
        Assert.Throws<ArgumentException>(() =>
            DynamicsCrmManagerMembershipQuery.BuildManagerAccountsQuery(Guid.Empty));
    }

    [Fact]
    public void Live_metadata_contract_accepts_all_ten_contact_lookups()
    {
        var metadata = DynamicsCrmManagerMembershipQuery.ManagerContactLookupAttributes
            .ToDictionary(attribute => attribute, _ => true);

        DynamicsCrmManagerMembershipQuery.ValidateManagerLookupMetadata(metadata);
    }

    [Fact]
    public void Live_metadata_contract_fails_closed_when_a_manager_lookup_is_missing()
    {
        var metadata = DynamicsCrmManagerMembershipQuery.ManagerContactLookupAttributes
            .Where(attribute => attribute != "new_viiiczonekzarzdu")
            .ToDictionary(attribute => attribute, _ => true);

        var exception = Assert.Throws<InvalidOperationException>(
            () => DynamicsCrmManagerMembershipQuery.ValidateManagerLookupMetadata(metadata));

        Assert.Contains("new_viiiczonekzarzdu", exception.Message);
    }

    [Fact]
    public void Live_metadata_contract_fails_closed_when_a_lookup_does_not_target_contact()
    {
        var metadata = DynamicsCrmManagerMembershipQuery.ManagerContactLookupAttributes
            .ToDictionary(attribute => attribute, _ => true);
        metadata["new_iczlonekzarzadu"] = false;

        Assert.Throws<InvalidOperationException>(
            () => DynamicsCrmManagerMembershipQuery.ValidateManagerLookupMetadata(metadata));
    }

    [Fact]
    public void Manager_lookup_logical_names_match_the_legacy_generated_CRM_model()
    {
        var expected = new[]
        {
            "new_kontaktpodstawowy",
            "new_iczlonekzarzadu",
            "new_iiczonekzarzdu",
            "new_iiiczonekzarzdu",
            "new_ivczonekzarzdu",
            "new_vczonekzarzdu",
            "new_viczonekzarzdu",
            "new_viiczonekzarzdu",
            "new_viiiczonekzarzdu",
            "new_ixczonekzarzdu"
        };

        Assert.Equal(expected, DynamicsCrmManagerMembershipQuery.ManagerContactLookupAttributes);
    }

    [Fact]
    public void Query_rejects_missing_contact_or_account_identity()
    {
        Assert.Throws<ArgumentException>(() =>
            DynamicsCrmManagerMembershipQuery.BuildMembershipQuery(Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() =>
            DynamicsCrmManagerMembershipQuery.BuildMembershipQuery(Guid.NewGuid(), Guid.Empty));
    }
}

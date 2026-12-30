using Npgsql;
using System.Security.Claims;
using ServiceApp.WebPortal.Api.Security;

namespace ServiceApp.WebPortal.Api.Reservations;

public static class ReservationEndpoints
{
    public static IEndpointRouteBuilder MapReservationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/tenants/{tenantId:guid}")
            .RequireAuthorization("PortalCognitoUser")
            .WithTags("Portal reservations");

        group.MapGet("/reservation-modules", async (
            Guid tenantId, ClaimsPrincipal principal,
            TenantContextResolver tenantContext, PortalReservationStore store,
            CancellationToken ct) =>
        {
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                return Results.Ok(new
                {
                    tenantId,
                    modules = ReservationModuleCatalog.All,
                    configured = await store.GetModulesAsync(tenantId, ct)
                });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException)
            {
                return DatabaseUnavailable();
            }
        });

        group.MapGet("/reservation-modules/{moduleKey}/resources", async (
            Guid tenantId, string moduleKey, ClaimsPrincipal principal,
            TenantContextResolver tenantContext, PortalReservationStore store,
            CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                return Results.Ok(await store.GetResourcesAsync(tenantId, tenantId, moduleKey, ct));
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException)
            {
                return DatabaseUnavailable();
            }
        });

        group.MapPost("/reservation-modules/{moduleKey}/resources", async (
            Guid tenantId, string moduleKey, CreateReservationResourceRequest request,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            // The currently verified Dynamics account is the community boundary.
            // A future multi-community tenant needs a separate CRM relationship resolver.
            if (request.CommunityId != tenantId)
                return Results.Forbid();
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            try
            {
                var id = await store.CreateResourceAsync(tenantId, moduleKey, request, subject, ct);
                return Results.Created(
                    $"/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/resources/{id}",
                    new { id, moduleKey, communityId = request.CommunityId });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        group.MapPatch("/reservation-modules/{moduleKey}/resources/{resourceId:guid}", async (
            Guid tenantId, string moduleKey, Guid resourceId,
            UpdateReservationResourceRequest request, ClaimsPrincipal principal,
            TenantContextResolver tenantContext, PortalReservationStore store,
            CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            try
            {
                await store.UpdateResourceAsync(tenantId, resourceId, moduleKey, request, subject, ct);
                return Results.Ok(new { id = resourceId, moduleKey, request.Active });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "Resource was not found in the selected module." });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        group.MapPut("/reservation-modules/{moduleKey}/settings", async (
            Guid tenantId, string moduleKey, UpdateReservationModuleSettingsRequest request,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            try
            {
                await store.UpdateModuleSettingsAsync(
                    tenantId, tenantId, moduleKey, request.Enabled, request.Policy, subject, ct);
                return Results.Ok(new { tenantId, moduleKey, enabled = request.Enabled });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        group.MapPost("/reservation-modules/{moduleKey}/availability-blocks", async (
            Guid tenantId, string moduleKey, ReservationAvailabilityBlockRequest request,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                var id = await store.CreateAvailabilityBlockAsync(
                    tenantId, moduleKey, request, subject, ct);
                return Results.Created(
                    $"/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/availability-blocks/{id}",
                    new { id, moduleKey, resourceId = request.ResourceId });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "Active resource in the selected module was not found." });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        group.MapDelete("/reservation-modules/{moduleKey}/availability-blocks/{blockId:guid}", async (
            Guid tenantId, string moduleKey, Guid blockId,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                await store.DeleteAvailabilityBlockAsync(
                    tenantId, blockId, moduleKey, subject, ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "Availability block was not found in the selected module." });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
        });

        group.MapGet("/reservations", async (
            Guid tenantId, DateTimeOffset from, DateTimeOffset to, string? moduleKey,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct,
            int page = 1, int pageSize = 100) =>
        {
            if (moduleKey is not null && !ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.BadRequest(new { error = "Unknown reservation module." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                var reservations = await store.GetReservationsAsync(
                    tenantId, tenantId, moduleKey, from, to, page, pageSize, ct);
                return Results.Ok(new { tenantId, from, to, reservations });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException)
            {
                return DatabaseUnavailable();
            }
        });

        group.MapGet("/reservation-modules/{moduleKey}/availability", async (
            Guid tenantId, string moduleKey, DateTimeOffset from, DateTimeOffset to,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            PortalReservationStore store, CancellationToken ct,
            int page = 1, int pageSize = 100) =>
        {
            if (!ReservationModuleCatalog.TryGet(moduleKey, out _))
                return Results.NotFound(new { error = "Reservation module was not found." });
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                var reservations = await store.GetReservationsAsync(
                    tenantId, tenantId, moduleKey, from, to, page, pageSize, ct);
                var resources = await store.GetResourcesAsync(tenantId, tenantId, moduleKey, ct);
                var blocks = await store.GetAvailabilityBlocksAsync(
                    tenantId, tenantId, moduleKey, from, to, page, pageSize, ct);
                return Results.Ok(new { tenantId, moduleKey, from, to, resources, reservations, blocks });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException)
            {
                return DatabaseUnavailable();
            }
        });

        group.MapPost("/reservations", async (
            Guid tenantId, CreateReservationRequest request,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            ICrmContactIdentityLinkResolver identityLinks,
            PortalReservationStore store, CancellationToken ct) =>
        {
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                var contactId = await identityLinks.ResolveActiveCrmContactIdAsync(subject, ct);
                if (contactId is null || contactId == Guid.Empty)
                    return Results.Forbid();
                var id = await store.CreateReservationAsync(
                    tenantId, request.ResourceId, contactId.Value, subject, request, ct);
                return Results.Created(
                    $"/api/v1/tenants/{tenantId}/reservations/{id}",
                    new { id, status = "created_or_existing" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "Reservation resource was not found." });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        group.MapPatch("/reservations/{reservationId:guid}", async (
            Guid tenantId, Guid reservationId, RescheduleReservationRequest request,
            ClaimsPrincipal principal, TenantContextResolver tenantContext,
            ICrmContactIdentityLinkResolver identityLinks,
            PortalReservationStore store, CancellationToken ct) =>
        {
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
                return Results.Forbid();
            var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
            if (accessFailure is not null) return accessFailure;
            try
            {
                var contactId = await identityLinks.ResolveActiveCrmContactIdAsync(subject, ct);
                if (contactId is null || contactId == Guid.Empty)
                    return Results.Forbid();
                await store.RescheduleReservationAsync(
                    tenantId, reservationId, subject, contactId.Value, request, ct);
                return Results.Ok(new { reservationId, status = "requested", updated = true });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "Reservation or resource was not found." });
            }
            catch (PortalReservationStoreUnavailableException)
            {
                return DatabaseUnavailable();
            }
            catch (NpgsqlException)
            {
                return DatabaseUnavailable();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        foreach (var action in new[] { "approve", "reject", "cancel", "complete" })
        {
            var capturedAction = action;
            group.MapPost($"/reservations/{{reservationId:guid}}/{capturedAction}", async (
                Guid tenantId, Guid reservationId, ReservationDecisionRequest request,
                ClaimsPrincipal principal, TenantContextResolver tenantContext,
                ICrmContactIdentityLinkResolver identityLinks,
                PortalReservationStore store, CancellationToken ct) =>
            {
                var subject = principal.FindFirst("sub")?.Value;
                if (string.IsNullOrWhiteSpace(subject))
                    return Results.Forbid();
                var accessFailure = await GetManagerAccessFailureAsync(principal, tenantId, tenantContext, ct);
                if (accessFailure is not null) return accessFailure;
                try
                {
                    var contactId = await identityLinks.ResolveActiveCrmContactIdAsync(subject, ct);
                    if (contactId is null || contactId == Guid.Empty)
                        return Results.Forbid();
                    await store.ChangeStatusAsync(
                        tenantId, reservationId, subject, contactId.Value,
                        capturedAction, request.Reason, ct);
                    return Results.Ok(new { reservationId, action = capturedAction });
                }
                catch (ArgumentException ex)
                {
                    return Results.BadRequest(new { error = ex.Message });
                }
                catch (KeyNotFoundException)
                {
                    return Results.NotFound(new { error = "Reservation was not found." });
                }
                catch (PortalReservationStoreUnavailableException)
                {
                    return DatabaseUnavailable();
                }
                catch (NpgsqlException)
                {
                    return DatabaseUnavailable();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Conflict(new { error = ex.Message });
                }
            });
        }

        return endpoints;
    }

    private static async Task<IResult?> GetManagerAccessFailureAsync(
        ClaimsPrincipal principal, Guid tenantId,
        TenantContextResolver tenantContext, CancellationToken ct)
    {
        try
        {
            return await tenantContext.ResolveAsync(principal, tenantId, ct) is not null
                ? null
                : Results.Forbid();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // A CRM/identity dependency failure is not an authorization denial.
            // Fail closed without disguising an outage as HTTP 403.
            return MembershipUnavailable();
        }
    }

    private static IResult MembershipUnavailable() =>
        Results.Problem(
            "Portal membership verification is temporarily unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult DatabaseUnavailable() =>
        Results.Problem(
            "Portal reservation storage is not configured or is temporarily unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
}

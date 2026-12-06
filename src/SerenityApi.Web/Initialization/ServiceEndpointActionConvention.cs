using Microsoft.AspNetCore.Mvc.ApplicationModels;
using SerenityApi.Authentication;
using SerenityApi.Warehouse;

namespace SerenityApi.Initialization;

// MVC can discover inherited public lifecycle methods as actions. Declare HTTP actions on the concrete controller.
internal sealed class ServiceEndpointActionConvention(bool tenantProofEnabled, bool warehouseCutoverEnabled) : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        if (!tenantProofEnabled)
            foreach (var tenantController in application.Controllers.Where(controller =>
                controller.Attributes.OfType<TenantProof.TenantProofEndpoint>().Any()).ToArray())
                application.Controllers.Remove(tenantController);

        if (warehouseCutoverEnabled)
        {
            var legacyWarehouse = application.Controllers.SingleOrDefault(controller =>
                controller.ControllerType.AsType() == typeof(WarehouseEndpoint));
            if (legacyWarehouse is not null)
                application.Controllers.Remove(legacyWarehouse);
        }
        else
        {
            var tenantWarehouse = application.Controllers.SingleOrDefault(controller =>
                controller.ControllerType.AsType() == typeof(TenantWarehouseEndpoint));
            if (tenantWarehouse is not null)
                foreach (var mutation in tenantWarehouse.Actions.Where(action =>
                    action.Attributes.OfType<TenantWarehouseCutover.MutationAttribute>().Any()).ToArray())
                    tenantWarehouse.Actions.Remove(mutation);
        }

        foreach (var controller in application.Controllers.Where(controller =>
            typeof(ServiceEndpoint).IsAssignableFrom(controller.ControllerType)))
        {
            var actionType = controller.ControllerType.AsType();
            foreach (var inheritedAction in controller.Actions.Where(action =>
                action.ActionMethod.DeclaringType != actionType).ToArray())
                controller.Actions.Remove(inheritedAction);
        }
    }
}

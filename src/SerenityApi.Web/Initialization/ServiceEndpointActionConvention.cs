using Microsoft.AspNetCore.Mvc.ApplicationModels;
using SerenityApi.Authentication;

namespace SerenityApi.Initialization;

// MVC can discover inherited public lifecycle methods as actions. Declare HTTP actions on the concrete controller.
internal sealed class ServiceEndpointActionConvention(bool tenantProofEnabled) : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        if (!tenantProofEnabled)
            foreach (var tenantController in application.Controllers.Where(controller =>
                controller.Attributes.OfType<TenantProof.TenantProofEndpoint>().Any()).ToArray())
                application.Controllers.Remove(tenantController);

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

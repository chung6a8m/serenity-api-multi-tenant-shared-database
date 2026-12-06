# SerenityApi.Sdk

This package contains the standalone .NET client for the Serenity API v1.7 contract. Initialize `ApiTransport` with an HTTPS authority and an access-token provider, then use the generated `ApiClient` to call the API. Use `ClientProfile` for authority, public client identifier, callback and scope configuration.

Administration mutations are explicit commands. Check the current profile with `GetMeAsync` and retrieve the current Version before a new mutation. When a response is lost, the outcome is unknown. The transport sends the command once.

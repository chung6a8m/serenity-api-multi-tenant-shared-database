-- Only synthetic IDs (hashed), relationships and lifecycle metadata.
SELECT
    JSON_QUERY((
        SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', Id), 2) AS idDigest,
               CONVERT(varchar(64), HASHBYTES('SHA2_256', ApplicationId), 2) AS applicationDigest,
               [Status] AS [status], [Type] AS [type], CreationDate AS created
        FROM auth.OpenIddictAuthorizations
        ORDER BY idDigest
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS authorizations,
    JSON_QUERY((
        SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', Id), 2) AS idDigest,
               CONVERT(varchar(64), HASHBYTES('SHA2_256', ApplicationId), 2) AS applicationDigest,
               CONVERT(varchar(64), HASHBYTES('SHA2_256', AuthorizationId), 2) AS authorizationDigest,
               [Status] AS [status], [Type] AS [type], CreationDate AS created,
               ExpirationDate AS expires, RedemptionDate AS redeemed
        FROM auth.OpenIddictTokens
        ORDER BY idDigest
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS tokens,
    JSON_QUERY((
        SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(char(36), Id)), 2) AS idDigest,
               CONVERT(varchar(64), HASHBYTES('SHA2_256', AuthorizationId), 2) AS authorizationDigest,
               CreatedAt AS created, AbsoluteExpiresAt AS absoluteExpiry, IdleExpiresAt AS idleExpiry,
               RefreshGeneration AS refreshGeneration, RevokedAt AS revoked,
               CleanupAttempts AS cleanupAttempts, CleanupCompletedAt AS cleanupCompleted
        FROM auth.TokenFamilies
        ORDER BY idDigest
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS families
FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;

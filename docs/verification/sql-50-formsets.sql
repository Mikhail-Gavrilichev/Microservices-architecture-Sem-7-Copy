SELECT count(*)::int
FROM "FormSets" AS f
WHERE f."GameId" = @__gameId_Value_0

SELECT f."Id", f."CreatedAt", f."GameId", f."Status", f."TeamId"
FROM "FormSets" AS f
WHERE f."GameId" = @__gameId_Value_0
ORDER BY f."Id" DESC
LIMIT @__p_2 OFFSET @__p_1

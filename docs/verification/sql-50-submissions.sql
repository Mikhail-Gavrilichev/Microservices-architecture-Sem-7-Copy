SELECT count(*)::int
FROM "Submissions" AS s

SELECT s."Id", s."Answer", s."CorrectAnswer", s."CreatedAt", s."FormId", s."GameId", s."GameName", s."PhotoFormId", s."PhotoPath", s."Status", s."TaskCondition", s."TaskId", s."TaskPoints", s."TaskPointsCaptured", s."TeamId"
FROM "Submissions" AS s
ORDER BY s."Id" DESC
LIMIT @__p_1 OFFSET @__p_0

SELECT count(*)::int
FROM "Games" AS g

SELECT count(*)::int
FROM "Games" AS g
WHERE g."Status" = 'Published'

SELECT count(*)::int
FROM "Tasks" AS t

SELECT count(*)::int
FROM "Tasks" AS t
WHERE t."Status" = 'Published'

SELECT g."Id", g."Name", g."Description", g."Rules", g."FormRules", g."Status", g."CreatedAt", (
    SELECT count(*)::int
    FROM "Tasks" AS t
    WHERE t."GameId" = g."Id") AS "TaskCount", (
    SELECT count(*)::int
    FROM "Tasks" AS t0
    WHERE t0."GameId" = g."Id" AND t0."Status" = 'Published') AS "PublishedTaskCount"
FROM "Games" AS g
ORDER BY g."Id" DESC
LIMIT @__p_1 OFFSET @__p_0

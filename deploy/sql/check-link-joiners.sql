-- READ-ONLY check: people who joined a workspace with a join link but have no AutVent login.
-- Changes nothing. Safe to run against any database, including production.
--
-- Background: a join link set to "people list only" (GrantsLogin = false) adds the person to the
-- workspace's people list (OrgPeople) but creates no login (Users) and no staff record (Staff).
-- The admin Users list shows logins only and the old People tab showed staff only, so these
-- joiners were invisible in the admin portal. Their records were saved correctly, so nothing needs
-- repairing: once the fix is deployed they show under Users > "Members without a login" and on the
-- workspace's People tab.

-- 1) Joiners per workspace, and how many have no login.
select b."Id"            as workspace_id,
       b."BusinessName"  as workspace,
       count(*)          as joined_with_link,
       count(*) filter (where not exists (
           select 1 from "Users" u
           where not u."IsDeleted" and lower(u."EmailAddress") = lower(r."EmailAddress"))) as without_login
from "WorkspaceJoinRequests" r
join "Businesses" b on b."Id" = r."BusinessId"
where not r."IsDeleted" and r."Status" = 3 -- Joined
group by b."Id", b."BusinessName"
order by without_login desc, joined_with_link desc;

-- 2) Anyone marked "joined" whose people-list record is missing or deleted.
--    This would be real lost data. Expected result: no rows.
select r."Id" as join_request_id, r."BusinessId", r."FullName", r."EmailAddress", r."JoinedAtUtc"
from "WorkspaceJoinRequests" r
left join "OrgPeople" p on p."Id" = r."PersonId" and not p."IsDeleted"
where not r."IsDeleted" and r."Status" = 3 and p."Id" is null; -- 3 = Joined

-- Meetings fixtures (issue #4739). Fictitious data only. Dates are relative to the run day (midnight UTC), so a re-run on the same day gives identical rows.
-- Fixture IDs: transcripts aaaaaaaa-0000-4000-8000-0000000000NN, tasks bbbbbbbb-0000-4000-8000-0000000000NN,
-- grants are derived from the transcript id and the AppUsers id (md5 uuid).
-- Replaces the whole content of MeetingTranscripts, MeetingAccessGrants and ProposedTasks.
DELETE FROM "ProposedTasks";
DELETE FROM "MeetingAccessGrants";
DELETE FROM "MeetingTranscripts";

INSERT INTO "MeetingTranscripts"
  ("Id", "AccessLevel", "ExtractionFailureCount", "Participants", "PlaudCreatedAt", "PlaudRecordingId", "RawTranscript", "ReceivedAt",
   "ReviewedAt", "ReviewedByUser", "Status", "Subject", "Summary")
SELECT ('aaaaaaaa-0000-4000-8000-0000000000' || to_char(n, 'FM00'))::uuid,
       (ARRAY['Public','Private','Restricted','Public','Private'])[n],
       0,
       ('["Test Participant ' || to_char(n, 'FM00') || '","Test Participant ' || to_char(n + 1, 'FM00') || '"]')::jsonb,
       CURRENT_DATE::timestamp - make_interval(days => n * 10),
       'fixture-recording-' || to_char(n, 'FM00'),
       'Speaker 1: This is an invented transcript number ' || n || '. Speaker 2: We discuss the fictitious test plan and agree on next steps.',
       CURRENT_DATE::timestamp - make_interval(days => n * 10) + interval '30 minutes',
       CASE WHEN n IN (2, 3) THEN CURRENT_DATE::timestamp - make_interval(days => n * 10) + interval '2 hours' END,
       CASE WHEN n IN (2, 3) THEN 'Test Reviewer' END,
       (ARRAY['PendingReview','Approved','PartiallyApproved','PendingReview','Approved'])[n],
       'Test meeting ' || to_char(n, 'FM00') || ' (fixture)',
       'Invented summary of test meeting ' || n || '. No real people or customers.'
FROM generate_series(1, 5) AS n;

INSERT INTO "ProposedTasks"
  ("Id", "Assignee", "AssigneeEmail", "Description", "DueDate", "ExternalTaskId", "IsManuallyAdded",
   "MeetingTranscriptId", "Status", "Title")
SELECT ('bbbbbbbb-0000-4000-8000-0000000000' || to_char((m - 1) * 3 + t, 'FM00'))::uuid,
       'Test Assignee ' || to_char(t, 'FM00'),
       'test' || to_char(t, 'FM00') || '@example.com',
       'Invented follow-up task ' || t || ' of test meeting ' || m || '.',
       CURRENT_DATE::timestamp + make_interval(days => t * 7),
       NULL,
       (t = 3),
       ('aaaaaaaa-0000-4000-8000-0000000000' || to_char(m, 'FM00'))::uuid,
       (ARRAY['Pending','Approved','Rejected'])[t],
       'Test task ' || t || ' (meeting ' || m || ')'
FROM generate_series(1, 5) AS m, generate_series(1, 3) AS t;

-- Grants for the Restricted meeting: every active staging user (AppUsers is staging-owned, not touched).
INSERT INTO "MeetingAccessGrants"
  ("Id", "GrantedAt", "GrantedByUserEmail", "MeetingTranscriptId", "UserDisplayName", "UserEmail")
SELECT md5('fixture-grant-' || u."Id"::text)::uuid,
       CURRENT_DATE::timestamp - interval '1 day',
       'fixtures@example.com',
       'aaaaaaaa-0000-4000-8000-000000000003'::uuid,
       u."DisplayName",
       u."Email"
FROM "AppUsers" u
WHERE u."IsActive";

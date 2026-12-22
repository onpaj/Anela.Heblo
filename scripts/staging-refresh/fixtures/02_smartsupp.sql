-- Smartsupp fixtures (issue #4739): 10 invented contacts and conversations with 3 messages each.
-- Fixture IDs: fixture-contact-NN, fixture-conv-NN, fixture-msg-NN-K. Test Customer NN / testNN@example.com.
-- Replaces the whole content of SmartsuppContacts, SmartsuppConversations, SmartsuppMessages
-- and SmartsuppConversationPresences (presences reference conversations).
DELETE FROM "SmartsuppMessages";
DELETE FROM "SmartsuppConversationPresences";
DELETE FROM "SmartsuppConversations";
DELETE FROM "SmartsuppContacts";

INSERT INTO "SmartsuppContacts"
  ("Id", "CreatedAt", "Email", "GdprApproved", "Name", "Note", "SyncedAt", "UpdatedAt")
SELECT 'fixture-contact-' || to_char(n, 'FM00'),
       CURRENT_DATE::timestamp - make_interval(days => n * 5 + 10),
       'test' || to_char(n, 'FM00') || '@example.com',
       true,
       'Test Customer ' || to_char(n, 'FM00'),
       'Invented contact for staging tests.',
       CURRENT_DATE::timestamp,
       CURRENT_DATE::timestamp - make_interval(days => n)
FROM generate_series(1, 10) AS n;

INSERT INTO "SmartsuppConversations"
  ("Id", "Channel", "ContactEmail", "ContactId", "ContactName", "CreatedAt", "Domain", "IsOffline", "IsServed",
   "IsUnread", "LastMessageAt", "LastMessagePreview", "Status", "Subject", "SyncedAt", "UpdatedAt")
SELECT 'fixture-conv-' || to_char(n, 'FM00'),
       'chat',
       'test' || to_char(n, 'FM00') || '@example.com',
       'fixture-contact-' || to_char(n, 'FM00'),
       'Test Customer ' || to_char(n, 'FM00'),
       CURRENT_DATE::timestamp - make_interval(days => n * 3),
       'shop.example.com',
       false,
       (n % 3 <> 0),
       (n % 3 = 0),
       CURRENT_DATE::timestamp - make_interval(days => n * 3) + interval '10 minutes',
       'Invented answer ' || n,
       (ARRAY['Open','Resolved','Pending'])[(n % 3) + 1],
       'Test conversation ' || to_char(n, 'FM00'),
       CURRENT_DATE::timestamp,
       CURRENT_DATE::timestamp - make_interval(days => n * 3) + interval '10 minutes'
FROM generate_series(1, 10) AS n;

INSERT INTO "SmartsuppMessages"
  ("Id", "AuthorName", "AuthorType", "Content", "ConversationId", "CreatedAt", "IsFirstReply", "IsOffline",
   "IsReply", "MessageType", "UpdatedAt")
SELECT 'fixture-msg-' || to_char(n, 'FM00') || '-' || k,
       CASE WHEN k = 2 THEN 'Test Agent' ELSE 'Test Customer ' || to_char(n, 'FM00') END,
       CASE WHEN k = 2 THEN 'Agent' ELSE 'Visitor' END,
       CASE k WHEN 1 THEN 'Invented question ' || n || ' about a fictitious order.'
              WHEN 2 THEN 'Invented answer ' || n || ' from the test agent.'
              ELSE 'Thank you, this is a fictitious test message.' END,
       'fixture-conv-' || to_char(n, 'FM00'),
       CURRENT_DATE::timestamp - make_interval(days => n * 3) + make_interval(mins => k * 4),
       (k = 2),
       false,
       (k = 2),
       'message',
       CURRENT_DATE::timestamp - make_interval(days => n * 3) + make_interval(mins => k * 4)
FROM generate_series(1, 10) AS n, generate_series(1, 3) AS k;

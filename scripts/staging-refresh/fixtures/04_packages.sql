-- Packages fixtures (issue #4739): 6 invented packages. Fixture ids 900001+, recipients Test Customer NN.
-- Replaces the whole content of Packages.
DELETE FROM "Packages";

INSERT INTO "Packages"
  ("Id", "CreatedAt", "CustomerName", "OrderCode", "PackageNumber", "PackedAt", "PackedBy", "PackedByUserId",
   "ShipmentGuid", "ShippingProviderCode", "ShippingProviderName", "TrackingNumber")
SELECT 900000 + n,
       CURRENT_DATE::timestamptz - make_interval(days => n),
       'Test Customer ' || to_char(n, 'FM00'),
       'FIXTURE-ORD-' || to_char(n, 'FM0000'),
       'FIXTURE-PKG-' || to_char(n, 'FM0000'),
       CURRENT_DATE::timestamptz - make_interval(days => n) + interval '20 minutes',
       'Test Packer',
       NULL,
       md5('fixture-shipment-' || n)::uuid,
       (ARRAY['PPL','ZASILKOVNA','GLS'])[(n % 3) + 1],
       (ARRAY['PPL','Zasilkovna','GLS'])[(n % 3) + 1],
       'FIXTURE-TRACK-' || to_char(n, 'FM0000')
FROM generate_series(1, 6) AS n;

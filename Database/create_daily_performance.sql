-- Modul Kinerja Harian: tabel daily_performance (PostgreSQL)
-- Dijalankan manual melalui DBeaver. Aplikasi tidak menjalankan file ini.

CREATE TABLE public.daily_performance (
	guid        uuid        NOT NULL DEFAULT gen_random_uuid(),
	user_id     uuid        NOT NULL,
	"date"      date        NOT NULL,
	work_plan   text        NULL,
	work_output text        NULL,
	created_at  timestamptz NOT NULL DEFAULT now(),
	updated_at  timestamptz NULL,
	usr_crt     text        NULL,
	usr_upd     text        NULL,

	CONSTRAINT pk_daily_performance PRIMARY KEY (guid),
	CONSTRAINT uq_daily_performance_user_id_date UNIQUE (user_id, "date"),
	CONSTRAINT fk_daily_performance_users_user_id
		FOREIGN KEY (user_id) REFERENCES public.users (guid) ON DELETE RESTRICT
);

-- Opsional: hanya jika tabel dibuat oleh role yang berbeda dari role koneksi aplikasi.
-- Ganti role_aplikasi dengan Username pada connection string backend.
-- GRANT SELECT, INSERT, UPDATE, DELETE ON public.daily_performance TO role_aplikasi;

-- Opsional: hanya jika database berada di Supabase, agar tabel tidak bisa diakses lewat Data API.
-- REVOKE ALL ON public.daily_performance FROM anon, authenticated;

-- Verifikasi
SELECT column_name, data_type, is_nullable, column_default
FROM information_schema.columns
WHERE table_schema = 'public' AND table_name = 'daily_performance'
ORDER BY ordinal_position;

namespace Clubhouse.Data;

/// <summary>
/// Save schema v11 (older saves are brought up to date by <see cref="Migrations"/>). One SQLite file per save slot; <c>PRAGMA user_version</c> holds the version.
/// Dates are day numbers (<see cref="DateOnly.DayNumber"/>), booleans 0/1, enums their numeric value.
/// Lists whose order matters carry an <c>ord</c> column. Never change a released version's tables:
/// add a migration to the next version instead (see the wiki, "Save compatibility").
/// </summary>
internal static class SaveSchema
{
    public const int Version = 17;

    /// <summary>
    /// Each club at the end of each season (v16), for its history: capacity, crowd, reputation, the value of its grounds,
    /// its training and academy ratings, revenue, and compact strings of its facility levels and its ground.
    /// </summary>
    public const string SeasonSnapshot = """
        CREATE TABLE season_snapshot(season INTEGER NOT NULL, club_id INTEGER NOT NULL, capacity INTEGER NOT NULL, average_crowd INTEGER NOT NULL,
            reputation INTEGER NOT NULL, infrastructure_value INTEGER NOT NULL, training_rating INTEGER NOT NULL, academy_rating INTEGER NOT NULL,
            revenue INTEGER NOT NULL, facilities TEXT NOT NULL, ground TEXT NOT NULL, PRIMARY KEY(season, club_id));
        """;

    /// <summary>Which campus facility stands on which plot of which site's layout (v17).</summary>
    public const string CampusPlot = """
        CREATE TABLE campus_plot(club_id INTEGER NOT NULL, site INTEGER NOT NULL, plot TEXT NOT NULL, facility TEXT NOT NULL,
            PRIMARY KEY(club_id, site, plot));
        """;

    /// <summary>Clubs with a training ground of their own (v14), and when it opened.</summary>
    public const string TrainingGround = """
        CREATE TABLE training_ground(club_id INTEGER PRIMARY KEY, opened INTEGER NOT NULL);
        """;

    /// <summary>Buildings on each club's land (v11): what, where, which way round, when built, condition.</summary>
    public const string EstateBuilding = """
        CREATE TABLE estate_building(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, key TEXT NOT NULL, x INTEGER NOT NULL, y INTEGER NOT NULL,
            turned INTEGER NOT NULL, built INTEGER NOT NULL, condition REAL NOT NULL, PRIMARY KEY(club_id, ord));
        """;

    /// <summary>Land bought round each ground, and sellers who won't talk until a date (v10). Plots are ids on the generated map.</summary>
    public const string Land = """
        CREATE TABLE land(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, parcel INTEGER NOT NULL, price INTEGER NOT NULL, bought INTEGER NOT NULL,
            PRIMARY KEY(club_id, ord));
        CREATE TABLE land_talk(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, parcel INTEGER NOT NULL, until INTEGER NOT NULL,
            PRIMARY KEY(club_id, ord));
        """;

    /// <summary>
    /// Each club's estate (v9): its setting and the version of the map generator, which the map is made from. Only what
    /// changes on the map is saved.
    /// </summary>
    public const string Estate = """
        CREATE TABLE estate(club_id INTEGER PRIMARY KEY, setting INTEGER NOT NULL, generator INTEGER NOT NULL);
        """;

    /// <summary>The ground rules each club's ground fails (v8): since when, the deadline, and whether it is enforced.</summary>
    public const string GroundIssue = """
        CREATE TABLE ground_issue(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, rule TEXT NOT NULL, since INTEGER NOT NULL,
            deadline INTEGER NOT NULL, enforced INTEGER NOT NULL, PRIMARY KEY(club_id, ord));
        """;

    /// <summary>How each club looks after its facilities (v7): the level of care, and whether the operations team repairs them.</summary>
    public const string FacilityCare = """
        CREATE TABLE facility_care(club_id INTEGER PRIMARY KEY, care INTEGER NOT NULL, delegated INTEGER NOT NULL);
        """;

    /// <summary>Stadium facilities (v6): each club's facilities above level 0, in catalogue order.</summary>
    public const string Facility = """
        CREATE TABLE facility(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, key TEXT NOT NULL, level INTEGER NOT NULL,
            condition REAL NOT NULL, built INTEGER, PRIMARY KEY(club_id, ord));
        """;

    /// <summary>Player records by club and season, and each club's history (v5).</summary>
    public const string Heritage = """
        CREATE TABLE player_club_season(ord INTEGER PRIMARY KEY, player_id INTEGER NOT NULL, club_id INTEGER NOT NULL,
            season INTEGER NOT NULL, apps INTEGER NOT NULL, starts INTEGER NOT NULL, minutes INTEGER NOT NULL, goals INTEGER NOT NULL,
            clean_sheets INTEGER NOT NULL);
        CREATE TABLE heritage_item(ord INTEGER PRIMARY KEY, club_id INTEGER NOT NULL, year INTEGER NOT NULL, kind INTEGER NOT NULL,
            text TEXT NOT NULL, before_save INTEGER NOT NULL);
        """;

    /// <summary>The ground's fittings (v4): floodlight level, video screens (a bit per side) and exterior level.</summary>
    public const string GroundFeature = """
        CREATE TABLE ground_feature(club_id INTEGER PRIMARY KEY, floodlights INTEGER NOT NULL, screens INTEGER NOT NULL,
            exterior INTEGER NOT NULL);
        """;

    /// <summary>Stand sections (v3): each stand's seating by kind and tier.</summary>
    public const string StandSection = """
        CREATE TABLE stand_section(club_id INTEGER NOT NULL, stand_ord INTEGER NOT NULL, ord INTEGER NOT NULL, kind TEXT NOT NULL,
            tier INTEGER NOT NULL, seats INTEGER NOT NULL, PRIMARY KEY(club_id, stand_ord, ord));
        """;

    /// <summary>The infrastructure change log (v2).</summary>
    public const string InfraChange = """
        CREATE TABLE infra_change(ord INTEGER PRIMARY KEY, date INTEGER NOT NULL, club_id INTEGER NOT NULL, stand INTEGER NOT NULL,
            kind INTEGER NOT NULL, seats_before INTEGER NOT NULL, seats_after INTEGER NOT NULL);
        """;

    public const string Create = """
        CREATE TABLE save_meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE operation_ledger(key TEXT PRIMARY KEY);

        CREATE TABLE competition(id INTEGER PRIMARY KEY, name TEXT NOT NULL, tier INTEGER NOT NULL, detail INTEGER NOT NULL,
            level REAL NOT NULL, rules_json TEXT NOT NULL, economics_json TEXT NOT NULL);
        CREATE TABLE competition_club(competition_id INTEGER NOT NULL, ord INTEGER NOT NULL, club_id INTEGER NOT NULL,
            PRIMARY KEY(competition_id, ord));
        CREATE TABLE movement(ord INTEGER PRIMARY KEY, upper_id INTEGER NOT NULL, lower_id INTEGER NOT NULL,
            relegated INTEGER NOT NULL, promoted INTEGER NOT NULL);

        CREATE TABLE club(id INTEGER PRIMARY KEY, name TEXT NOT NULL, short_name TEXT NOT NULL, competition_id INTEGER NOT NULL,
            reputation INTEGER NOT NULL, balance INTEGER NOT NULL, wage_budget INTEGER NOT NULL, transfer_budget INTEGER NOT NULL,
            manager_id INTEGER, formation INTEGER NOT NULL, pressing INTEGER NOT NULL, tempo INTEGER NOT NULL, line INTEGER NOT NULL,
            caretaker_id INTEGER, vacant_since INTEGER, hire_decision_date INTEGER, current_stint INTEGER);
        CREATE TABLE club_kit(club_id INTEGER PRIMARY KEY, kit_primary INTEGER NOT NULL, kit_secondary INTEGER NOT NULL);
        CREATE TABLE club_staff(club_id INTEGER NOT NULL, role INTEGER NOT NULL, person_id INTEGER NOT NULL, PRIMARY KEY(club_id, role));
        CREATE TABLE stand(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, side INTEGER NOT NULL,
            condition REAL NOT NULL, status INTEGER NOT NULL, closed_seats INTEGER NOT NULL,
            roof INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(club_id, ord));
        CREATE TABLE board(club_id INTEGER PRIMARY KEY, ambition INTEGER NOT NULL, patience INTEGER NOT NULL, prudence INTEGER NOT NULL,
            wealth INTEGER NOT NULL, squad_rank INTEGER NOT NULL, expected_ppg REAL NOT NULL, confidence REAL NOT NULL,
            results REAL NOT NULL, finances REAL NOT NULL, objectives_score REAL NOT NULL, matches_in_charge INTEGER NOT NULL,
            ultimatum_matches_left INTEGER, warning_sent INTEGER NOT NULL, wage_bill_at_appointment INTEGER NOT NULL,
            wage_warning_sent INTEGER NOT NULL, wage_breach_months INTEGER NOT NULL, recent_points BLOB NOT NULL);
        CREATE TABLE board_objective(club_id INTEGER NOT NULL, ord INTEGER NOT NULL, kind INTEGER NOT NULL, target INTEGER NOT NULL,
            importance INTEGER NOT NULL, text TEXT NOT NULL, status INTEGER NOT NULL, PRIMARY KEY(club_id, ord));

        CREATE TABLE person(id INTEGER PRIMARY KEY, kind INTEGER NOT NULL, first_name TEXT NOT NULL, last_name TEXT NOT NULL,
            birth_date INTEGER NOT NULL);
        CREATE TABLE player(person_id INTEGER PRIMARY KEY, position INTEGER NOT NULL,
            finishing INTEGER NOT NULL, passing INTEGER NOT NULL, tackling INTEGER NOT NULL, pace INTEGER NOT NULL,
            stamina INTEGER NOT NULL, positioning INTEGER NOT NULL, goalkeeping INTEGER NOT NULL, aggression INTEGER NOT NULL,
            potential REAL NOT NULL, fitness REAL NOT NULL, morale REAL NOT NULL, injured_until INTEGER, ban_matches INTEGER NOT NULL,
            season_yellows INTEGER NOT NULL, retired INTEGER NOT NULL, club_id INTEGER, free_agent_since INTEGER, loan_id INTEGER,
            listed INTEGER NOT NULL, apps INTEGER NOT NULL, goals INTEGER NOT NULL);
        CREATE TABLE manager(person_id INTEGER PRIMARY KEY, reputation INTEGER NOT NULL, club_id INTEGER, unemployed_since INTEGER,
            retired INTEGER NOT NULL, is_human INTEGER NOT NULL);
        CREATE TABLE staff(person_id INTEGER PRIMARY KEY, role INTEGER NOT NULL, coaching INTEGER NOT NULL, tactical INTEGER NOT NULL,
            judging INTEGER NOT NULL, medical INTEGER NOT NULL, youth INTEGER NOT NULL, club_id INTEGER, unemployed_since INTEGER,
            retired INTEGER NOT NULL);
        CREATE TABLE contract(id INTEGER PRIMARY KEY, person_id INTEGER NOT NULL, club_id INTEGER NOT NULL, kind INTEGER NOT NULL,
            start_date INTEGER NOT NULL, end_date INTEGER NOT NULL, weekly_wage INTEGER NOT NULL, status INTEGER NOT NULL);
        CREATE TABLE manager_stint(id INTEGER PRIMARY KEY, manager_id INTEGER NOT NULL, club_id INTEGER NOT NULL,
            start_date INTEGER NOT NULL, tier INTEGER NOT NULL, end_date INTEGER, end_reason INTEGER NOT NULL, end_detail TEXT,
            played INTEGER NOT NULL, won INTEGER NOT NULL, drawn INTEGER NOT NULL, lost INTEGER NOT NULL, expected_points REAL NOT NULL);

        CREATE TABLE fixture(ord INTEGER PRIMARY KEY, id INTEGER NOT NULL, competition_id INTEGER NOT NULL, season_year INTEGER NOT NULL,
            round INTEGER NOT NULL, date INTEGER NOT NULL, home_id INTEGER NOT NULL, away_id INTEGER NOT NULL, played INTEGER NOT NULL,
            home_goals INTEGER NOT NULL, away_goals INTEGER NOT NULL, attendance INTEGER NOT NULL, events BLOB);
        CREATE TABLE finance_chunk(first_ord INTEGER PRIMARY KEY, year INTEGER NOT NULL, count INTEGER NOT NULL, data BLOB NOT NULL);
        CREATE TABLE honour(ord INTEGER PRIMARY KEY, season_year INTEGER NOT NULL, competition_id INTEGER NOT NULL,
            club_id INTEGER NOT NULL, kind INTEGER NOT NULL);
        CREATE TABLE season_record(ord INTEGER PRIMARY KEY, season_year INTEGER NOT NULL, competition_id INTEGER NOT NULL,
            top_scorer INTEGER, top_scorer_goals INTEGER NOT NULL);
        CREATE TABLE season_table_row(record_ord INTEGER NOT NULL, ord INTEGER NOT NULL, club_id INTEGER NOT NULL,
            position INTEGER NOT NULL, played INTEGER NOT NULL, won INTEGER NOT NULL, drawn INTEGER NOT NULL, lost INTEGER NOT NULL,
            goals_for INTEGER NOT NULL, goals_against INTEGER NOT NULL, points INTEGER NOT NULL, PRIMARY KEY(record_ord, ord));
        CREATE TABLE news(ord INTEGER PRIMARY KEY, text TEXT NOT NULL);

        CREATE TABLE transfer(ord INTEGER PRIMARY KEY, id INTEGER NOT NULL, date INTEGER NOT NULL, season_year INTEGER NOT NULL,
            player_id INTEGER NOT NULL, from_club INTEGER, to_club INTEGER NOT NULL, fee INTEGER NOT NULL, kind INTEGER NOT NULL);
        CREATE TABLE loan(id INTEGER PRIMARY KEY, player_id INTEGER NOT NULL, parent_id INTEGER NOT NULL, borrower_id INTEGER NOT NULL,
            start_date INTEGER NOT NULL, end_date INTEGER NOT NULL, wage_share REAL NOT NULL, active INTEGER NOT NULL);
        CREATE TABLE facility_project(id INTEGER PRIMARY KEY, club_id INTEGER NOT NULL, stand INTEGER NOT NULL, cost INTEGER NOT NULL,
            added_seats INTEGER NOT NULL, closed_seats INTEGER NOT NULL, start_date INTEGER NOT NULL, end_date INTEGER NOT NULL,
            status INTEGER NOT NULL, work INTEGER NOT NULL DEFAULT 0, section TEXT NOT NULL DEFAULT 'seated', facility TEXT,
            facility_level INTEGER NOT NULL DEFAULT 0, staged INTEGER NOT NULL DEFAULT 0, paid INTEGER NOT NULL DEFAULT 0);

        CREATE TABLE career(id INTEGER PRIMARY KEY CHECK (id = 1), manager_id INTEGER NOT NULL, club_id INTEGER,
            next_inbox_id INTEGER NOT NULL, selected_starters BLOB, selected_bench BLOB);
        CREATE TABLE delegation(department INTEGER PRIMARY KEY, mode INTEGER NOT NULL, approval_limit INTEGER NOT NULL);
        CREATE TABLE inbox_item(ord INTEGER PRIMARY KEY, id INTEGER NOT NULL, date INTEGER NOT NULL, category INTEGER NOT NULL,
            title TEXT NOT NULL, body TEXT NOT NULL, stops_time INTEGER NOT NULL, decision INTEGER NOT NULL, outcome INTEGER NOT NULL,
            read INTEGER NOT NULL, subject INTEGER NOT NULL, wage INTEGER NOT NULL, years INTEGER NOT NULL, amount INTEGER NOT NULL,
            other INTEGER NOT NULL, share REAL NOT NULL, expires INTEGER);
        CREATE TABLE department_log(ord INTEGER PRIMARY KEY, date INTEGER NOT NULL, department INTEGER NOT NULL, delegate TEXT NOT NULL,
            action TEXT NOT NULL, reason TEXT NOT NULL);
        CREATE TABLE job_application(club_id INTEGER PRIMARY KEY);
        CREATE TABLE job_offer(ord INTEGER PRIMARY KEY, club_id INTEGER NOT NULL, expires INTEGER NOT NULL, inbox_id INTEGER NOT NULL);
        """;

    /// <summary>Indexes for the queries history screens will run; created after the bulk insert, which is faster.</summary>
    public const string Indexes = """
        CREATE INDEX ix_fixture_season_date ON fixture(season_year, date);
        CREATE INDEX ix_contract_club ON contract(club_id, status);
        CREATE INDEX ix_contract_person ON contract(person_id);
        CREATE INDEX ix_finance_year ON finance_chunk(year);
        CREATE INDEX ix_transfer_player ON transfer(player_id);
        """;
}

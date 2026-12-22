using System;
using System.Collections.Generic;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace Quickplay
{
    internal enum QuickplayTextKey
    {
        Quickplay,
        FindNewMatch,
        WaitingForPreviousConnection,
        Searching,
        MeasuringLatency,
        Joining,
        JoiningAttempt,
        PlayersCount,
        NoLobbiesFound,
        NoLobbiesMatchedFilters,
        CouldNotJoin,
        SearchError,
        BrowseLobbies,
        HostGame,
        KeepSearching,
        KeepSearchingNoLobbiesCountdown,
        KeepSearchingFilteredCountdown,
        KeepSearchingJoinFailedCountdown,
        LowPopulationCountdown,
        FindNow,
        StayInLobby,
        MatchEndedCountdown,
        LobbyClosedCountdown,
        TimedOutCountdown,
        RulesClassic,
        RulesProGolf,
        RulesCustom,
        HoleProgress,
        DrivingRange
    }

    internal static class QuickplayLocalization
    {
        private static readonly Dictionary<QuickplayTextKey, string> English = new Dictionary<QuickplayTextKey, string>
        {
            { QuickplayTextKey.Quickplay, "Quickplay" },
            { QuickplayTextKey.FindNewMatch, "Find new match" },
            { QuickplayTextKey.WaitingForPreviousConnection, "Waiting for previous connection to finish..." },
            { QuickplayTextKey.Searching, "Searching for a lobby..." },
            { QuickplayTextKey.MeasuringLatency, "Measuring latency..." },
            { QuickplayTextKey.Joining, "Joining \"{0}\"..." },
            { QuickplayTextKey.JoiningAttempt, "Joining \"{0}\" ({1}/{2})..." },
            { QuickplayTextKey.PlayersCount, "{0}/{1} players" },
            { QuickplayTextKey.NoLobbiesFound, "No available public lobbies found." },
            { QuickplayTextKey.NoLobbiesMatchedFilters, "No public lobbies matched your Quickplay filters ({0} filtered out)." },
            { QuickplayTextKey.CouldNotJoin, "Could not join an available lobby." },
            { QuickplayTextKey.SearchError, "Quickplay encountered an error while searching for a lobby." },
            { QuickplayTextKey.BrowseLobbies, "Browse Lobbies" },
            { QuickplayTextKey.HostGame, "Host Game" },
            { QuickplayTextKey.KeepSearching, "Keep Searching" },
            { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "No lobbies available yet. Searching again in {0}s..." },
            { QuickplayTextKey.KeepSearchingFilteredCountdown, "No lobbies matched your filters ({1} filtered out). Searching again in {0}s..." },
            { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Could not join an available lobby. Searching again in {0}s..." },
            { QuickplayTextKey.LowPopulationCountdown, "Lobby dropped to {0} players. Finding a new lobby in {1}s..." },
            { QuickplayTextKey.FindNow, "Find Now" },
            { QuickplayTextKey.StayInLobby, "Stay in Lobby" },
            { QuickplayTextKey.MatchEndedCountdown, "Match ended. Finding a new lobby in {0}s..." },
            { QuickplayTextKey.LobbyClosedCountdown, "Host closed the lobby. Finding a new lobby in {0}s..." },
            { QuickplayTextKey.TimedOutCountdown, "Connection to host timed out. Finding a new lobby in {0}s..." },
            { QuickplayTextKey.RulesClassic, "Classic" },
            { QuickplayTextKey.RulesProGolf, "Pro Golf" },
            { QuickplayTextKey.RulesCustom, "Custom" },
            { QuickplayTextKey.HoleProgress, "Hole {0}/{1}" },
            { QuickplayTextKey.DrivingRange, "Driving Range" }
        };

        private static readonly Dictionary<string, Dictionary<QuickplayTextKey, string>> Tables =
            new Dictionary<string, Dictionary<QuickplayTextKey, string>>(StringComparer.OrdinalIgnoreCase)
            {
                { "en", English },
                {
                    "zh-CN", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "快速匹配" },
                        { QuickplayTextKey.FindNewMatch, "寻找新对局" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "正在等待上一次连接结束..." },
                        { QuickplayTextKey.Searching, "正在搜索大厅..." },
                        { QuickplayTextKey.MeasuringLatency, "正在测量延迟..." },
                        { QuickplayTextKey.Joining, "正在加入“{0}”..." },
                        { QuickplayTextKey.JoiningAttempt, "正在加入“{0}” ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1}名玩家" },
                        { QuickplayTextKey.NoLobbiesFound, "未找到可用的公开大厅。" },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "没有符合筛选条件的公开大厅（已过滤 {0} 个）。" },
                        { QuickplayTextKey.CouldNotJoin, "无法加入可用的大厅。" },
                        { QuickplayTextKey.SearchError, "快速匹配在搜索大厅时出错。" },
                        { QuickplayTextKey.BrowseLobbies, "浏览大厅" },
                        { QuickplayTextKey.HostGame, "创建房间" },
                        { QuickplayTextKey.KeepSearching, "继续搜索" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "暂无可用大厅。{0}秒后再次搜索..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "没有符合筛选条件的大厅（已过滤 {1} 个）。{0}秒后再次搜索..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "无法加入可用的大厅。{0}秒后再次搜索..." },
                        { QuickplayTextKey.LowPopulationCountdown, "大厅人数已降至 {0} 人。{1}秒后寻找新大厅..." },
                        { QuickplayTextKey.FindNow, "立即寻找" },
                        { QuickplayTextKey.StayInLobby, "留在大厅" },
                        { QuickplayTextKey.MatchEndedCountdown, "比赛已结束。{0}秒后寻找新大厅..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "房主关闭了大厅。{0}秒后寻找新大厅..." },
                        { QuickplayTextKey.TimedOutCountdown, "与房主的连接超时。{0}秒后寻找新大厅..." },
                        { QuickplayTextKey.RulesClassic, "经典" },
                        { QuickplayTextKey.RulesProGolf, "职业高尔夫" },
                        { QuickplayTextKey.RulesCustom, "自定义" },
                        { QuickplayTextKey.HoleProgress, "第{0}/{1}洞" },
                        { QuickplayTextKey.DrivingRange, "练习场" }
                    }
                },
                {
                    "zh-TW", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "快速配對" },
                        { QuickplayTextKey.FindNewMatch, "尋找新對戰" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "正在等待上一次連線結束..." },
                        { QuickplayTextKey.Searching, "正在搜尋大廳..." },
                        { QuickplayTextKey.MeasuringLatency, "正在測量延遲..." },
                        { QuickplayTextKey.Joining, "正在加入「{0}」..." },
                        { QuickplayTextKey.JoiningAttempt, "正在加入「{0}」 ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1}名玩家" },
                        { QuickplayTextKey.NoLobbiesFound, "找不到可用的公開大廳。" },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "沒有符合篩選條件的公開大廳（已過濾 {0} 個）。" },
                        { QuickplayTextKey.CouldNotJoin, "無法加入可用的大廳。" },
                        { QuickplayTextKey.SearchError, "快速配對在搜尋大廳時發生錯誤。" },
                        { QuickplayTextKey.BrowseLobbies, "瀏覽大廳" },
                        { QuickplayTextKey.HostGame, "建立房間" },
                        { QuickplayTextKey.KeepSearching, "繼續搜尋" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "目前沒有可用大廳。{0}秒後再次搜尋..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "沒有符合篩選條件的大廳（已過濾 {1} 個）。{0}秒後再次搜尋..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "無法加入可用的大廳。{0}秒後再次搜尋..." },
                        { QuickplayTextKey.LowPopulationCountdown, "大廳人數已降至 {0} 人。{1}秒後尋找新大廳..." },
                        { QuickplayTextKey.FindNow, "立即尋找" },
                        { QuickplayTextKey.StayInLobby, "留在大廳" },
                        { QuickplayTextKey.MatchEndedCountdown, "比賽已結束。{0}秒後尋找新大廳..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "房主已關閉大廳。{0}秒後尋找新大廳..." },
                        { QuickplayTextKey.TimedOutCountdown, "與房主的連線逾時。{0}秒後尋找新大廳..." },
                        { QuickplayTextKey.RulesClassic, "經典" },
                        { QuickplayTextKey.RulesProGolf, "職業高爾夫" },
                        { QuickplayTextKey.RulesCustom, "自訂" },
                        { QuickplayTextKey.HoleProgress, "第{0}/{1}洞" },
                        { QuickplayTextKey.DrivingRange, "練習場" }
                    }
                },
                {
                    "fr", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Partie rapide" },
                        { QuickplayTextKey.FindNewMatch, "Trouver une partie" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "En attente de la fin de la connexion précédente..." },
                        { QuickplayTextKey.Searching, "Recherche d'un salon..." },
                        { QuickplayTextKey.MeasuringLatency, "Mesure de la latence..." },
                        { QuickplayTextKey.Joining, "Connexion à « {0} »..." },
                        { QuickplayTextKey.JoiningAttempt, "Connexion à « {0} » ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} joueurs" },
                        { QuickplayTextKey.NoLobbiesFound, "Aucun salon public disponible trouvé." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Aucun salon public ne correspond à vos filtres ({0} exclus)." },
                        { QuickplayTextKey.CouldNotJoin, "Impossible de rejoindre un salon disponible." },
                        { QuickplayTextKey.SearchError, "Une erreur est survenue lors de la recherche d'un salon." },
                        { QuickplayTextKey.BrowseLobbies, "Parcourir les salons" },
                        { QuickplayTextKey.HostGame, "Héberger" },
                        { QuickplayTextKey.KeepSearching, "Continuer la recherche" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Aucun salon disponible pour l'instant. Nouvelle recherche dans {0} s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Aucun salon ne correspond à vos filtres ({1} exclus). Nouvelle recherche dans {0} s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Impossible de rejoindre un salon disponible. Nouvelle recherche dans {0} s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Le salon est passé à {0} joueurs. Nouveau salon dans {1} s..." },
                        { QuickplayTextKey.FindNow, "Trouver maintenant" },
                        { QuickplayTextKey.StayInLobby, "Rester dans le salon" },
                        { QuickplayTextKey.MatchEndedCountdown, "Partie terminée. Nouveau salon dans {0} s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "L'hôte a fermé le salon. Nouveau salon dans {0} s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Connexion à l'hôte expirée. Nouveau salon dans {0} s..." },
                        { QuickplayTextKey.RulesClassic, "Classique" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Personnalisé" },
                        { QuickplayTextKey.HoleProgress, "Trou {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Practice" }
                    }
                },
                {
                    "de", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Schnellspiel" },
                        { QuickplayTextKey.FindNewMatch, "Spiel suchen" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Warte auf Abschluss der vorherigen Verbindung..." },
                        { QuickplayTextKey.Searching, "Suche nach einer Lobby..." },
                        { QuickplayTextKey.MeasuringLatency, "Latenz wird gemessen..." },
                        { QuickplayTextKey.Joining, "Trete „{0}“ bei..." },
                        { QuickplayTextKey.JoiningAttempt, "Trete „{0}“ bei ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} Spieler" },
                        { QuickplayTextKey.NoLobbiesFound, "Keine verfügbaren öffentlichen Lobbys gefunden." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Keine öffentlichen Lobbys entsprechen deinen Filtern ({0} ausgefiltert)." },
                        { QuickplayTextKey.CouldNotJoin, "Konnte keiner verfügbaren Lobby beitreten." },
                        { QuickplayTextKey.SearchError, "Beim Suchen einer Lobby ist ein Fehler aufgetreten." },
                        { QuickplayTextKey.BrowseLobbies, "Lobbys durchsuchen" },
                        { QuickplayTextKey.HostGame, "Spiel hosten" },
                        { QuickplayTextKey.KeepSearching, "Weiter suchen" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Noch keine Lobbys verfügbar. Erneute Suche in {0} s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Keine Lobbys entsprechen deinen Filtern ({1} ausgefiltert). Erneute Suche in {0} s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Konnte keiner verfügbaren Lobby beitreten. Erneute Suche in {0} s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Lobby ist auf {0} Spieler gesunken. Neue Lobby in {1} s..." },
                        { QuickplayTextKey.FindNow, "Jetzt suchen" },
                        { QuickplayTextKey.StayInLobby, "In Lobby bleiben" },
                        { QuickplayTextKey.MatchEndedCountdown, "Match beendet. Neue Lobby wird in {0} s gesucht..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Host hat die Lobby geschlossen. Neue Lobby in {0} s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Verbindung zum Host getrennt. Neue Lobby in {0} s..." },
                        { QuickplayTextKey.RulesClassic, "Klassisch" },
                        { QuickplayTextKey.RulesProGolf, "Profi-Golf" },
                        { QuickplayTextKey.RulesCustom, "Benutzerdef." },
                        { QuickplayTextKey.HoleProgress, "Loch {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Driving Range" }
                    }
                },
                {
                    "id", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Main Cepat" },
                        { QuickplayTextKey.FindNewMatch, "Cari Pertandingan" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Menunggu koneksi sebelumnya selesai..." },
                        { QuickplayTextKey.Searching, "Mencari lobi..." },
                        { QuickplayTextKey.MeasuringLatency, "Mengukur latensi..." },
                        { QuickplayTextKey.Joining, "Bergabung ke \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Bergabung ke \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} pemain" },
                        { QuickplayTextKey.NoLobbiesFound, "Tidak ada lobi publik yang tersedia." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Tidak ada lobi publik yang sesuai filter ({0} tersaring)." },
                        { QuickplayTextKey.CouldNotJoin, "Tidak dapat bergabung ke lobi yang tersedia." },
                        { QuickplayTextKey.SearchError, "Terjadi kesalahan saat mencari lobi." },
                        { QuickplayTextKey.BrowseLobbies, "Jelajahi Lobi" },
                        { QuickplayTextKey.HostGame, "Buat Game" },
                        { QuickplayTextKey.KeepSearching, "Terus Mencari" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Belum ada lobi yang tersedia. Mencari lagi dalam {0} dtk..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Tidak ada lobi yang sesuai filter ({1} tersaring). Mencari lagi dalam {0} dtk..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Tidak dapat bergabung ke lobi yang tersedia. Mencari lagi dalam {0} dtk..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Lobi turun menjadi {0} pemain. Mencari lobi baru dalam {1} dtk..." },
                        { QuickplayTextKey.FindNow, "Cari Sekarang" },
                        { QuickplayTextKey.StayInLobby, "Tetap di Lobi" },
                        { QuickplayTextKey.MatchEndedCountdown, "Pertandingan selesai. Mencari lobi baru dalam {0} dtk..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Host menutup lobi. Mencari lobi baru dalam {0} dtk..." },
                        { QuickplayTextKey.TimedOutCountdown, "Koneksi ke host habis waktu. Mencari lobi baru dalam {0} dtk..." },
                        { QuickplayTextKey.RulesClassic, "Klasik" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Kustom" },
                        { QuickplayTextKey.HoleProgress, "Hole {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Driving Range" }
                    }
                },
                {
                    "it", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Partita rapida" },
                        { QuickplayTextKey.FindNewMatch, "Trova partita" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "In attesa del completamento della connessione precedente..." },
                        { QuickplayTextKey.Searching, "Ricerca di una lobby..." },
                        { QuickplayTextKey.MeasuringLatency, "Misurazione latenza..." },
                        { QuickplayTextKey.Joining, "Accesso a \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Accesso a \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} giocatori" },
                        { QuickplayTextKey.NoLobbiesFound, "Nessuna lobby pubblica disponibile trovata." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Nessuna lobby pubblica corrisponde ai tuoi filtri ({0} escluse)." },
                        { QuickplayTextKey.CouldNotJoin, "Impossibile unirsi a una lobby disponibile." },
                        { QuickplayTextKey.SearchError, "Si è verificato un errore durante la ricerca di una lobby." },
                        { QuickplayTextKey.BrowseLobbies, "Sfoglia lobby" },
                        { QuickplayTextKey.HostGame, "Crea partita" },
                        { QuickplayTextKey.KeepSearching, "Continua a cercare" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Nessuna lobby ancora disponibile. Nuova ricerca tra {0}s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Nessuna lobby corrisponde ai tuoi filtri ({1} escluse). Nuova ricerca tra {0}s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Impossibile unirsi a una lobby disponibile. Nuova ricerca tra {0}s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "La lobby è scesa a {0} giocatori. Nuova lobby tra {1}s..." },
                        { QuickplayTextKey.FindNow, "Trova ora" },
                        { QuickplayTextKey.StayInLobby, "Resta nella lobby" },
                        { QuickplayTextKey.MatchEndedCountdown, "Partita terminata. Nuova lobby tra {0}s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "L'host ha chiuso la lobby. Nuova lobby tra {0}s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Connessione all'host scaduta. Nuova lobby tra {0}s..." },
                        { QuickplayTextKey.RulesClassic, "Classico" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Personal." },
                        { QuickplayTextKey.HoleProgress, "Buca {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Campo pratica" }
                    }
                },
                {
                    "ja", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "クイックプレイ" },
                        { QuickplayTextKey.FindNewMatch, "新しい試合を探す" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "前回の接続の終了を待っています..." },
                        { QuickplayTextKey.Searching, "ロビーを検索中..." },
                        { QuickplayTextKey.MeasuringLatency, "通信遅延を測定中..." },
                        { QuickplayTextKey.Joining, "「{0}」に参加中..." },
                        { QuickplayTextKey.JoiningAttempt, "「{0}」に参加中 ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1}人" },
                        { QuickplayTextKey.NoLobbiesFound, "参加可能な公開ロビーが見つかりませんでした。" },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "フィルター条件に一致する公開ロビーがありません（{0}件を除外）。" },
                        { QuickplayTextKey.CouldNotJoin, "参加可能なロビーに参加できませんでした。" },
                        { QuickplayTextKey.SearchError, "ロビーの検索中にエラーが発生しました。" },
                        { QuickplayTextKey.BrowseLobbies, "ロビー一覧" },
                        { QuickplayTextKey.HostGame, "ホストする" },
                        { QuickplayTextKey.KeepSearching, "検索を続ける" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "参加可能なロビーがまだありません。{0}秒後に再検索します..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "フィルター条件に一致するロビーがありません（{1}件除外）。{0}秒後に再検索します..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "参加可能なロビーに参加できませんでした。{0}秒後に再検索します..." },
                        { QuickplayTextKey.LowPopulationCountdown, "ロビーの人数が{0}人に減少しました。{1}秒後に新しいロビーを探します..." },
                        { QuickplayTextKey.FindNow, "今すぐ探す" },
                        { QuickplayTextKey.StayInLobby, "ロビーに残る" },
                        { QuickplayTextKey.MatchEndedCountdown, "試合終了。{0}秒後に新しいロビーを探します..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "ホストがロビーを閉じました。{0}秒後に新しいロビーを探します..." },
                        { QuickplayTextKey.TimedOutCountdown, "ホストとの接続がタイムアウトしました。{0}秒後に新しいロビーを探します..." },
                        { QuickplayTextKey.RulesClassic, "クラシック" },
                        { QuickplayTextKey.RulesProGolf, "プロゴルフ" },
                        { QuickplayTextKey.RulesCustom, "カスタム" },
                        { QuickplayTextKey.HoleProgress, "ホール {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "練習場" }
                    }
                },
                {
                    "ko", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "빠른 대전" },
                        { QuickplayTextKey.FindNewMatch, "새 매치 찾기" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "이전 연결이 종료되기를 기다리는 중..." },
                        { QuickplayTextKey.Searching, "로비 검색 중..." },
                        { QuickplayTextKey.MeasuringLatency, "지연 시간 측정 중..." },
                        { QuickplayTextKey.Joining, "\"{0}\" 참가 중..." },
                        { QuickplayTextKey.JoiningAttempt, "\"{0}\" 참가 중 ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1}명" },
                        { QuickplayTextKey.NoLobbiesFound, "참가 가능한 공개 로비를 찾을 수 없습니다." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "필터 조건에 맞는 공개 로비가 없습니다({0}개 제외됨)." },
                        { QuickplayTextKey.CouldNotJoin, "사용 가능한 로비에 참가할 수 없습니다." },
                        { QuickplayTextKey.SearchError, "로비를 검색하는 중 오류가 발생했습니다." },
                        { QuickplayTextKey.BrowseLobbies, "로비 찾아보기" },
                        { QuickplayTextKey.HostGame, "방 만들기" },
                        { QuickplayTextKey.KeepSearching, "계속 검색" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "아직 참가 가능한 로비가 없습니다. {0}초 후 다시 검색합니다..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "필터 조건에 맞는 로비가 없습니다({1}개 제외됨). {0}초 후 다시 검색합니다..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "사용 가능한 로비에 참가할 수 없습니다. {0}초 후 다시 검색합니다..." },
                        { QuickplayTextKey.LowPopulationCountdown, "로비 인원이 {0}명으로 줄었습니다. {1}초 후 새 로비를 찾습니다..." },
                        { QuickplayTextKey.FindNow, "지금 찾기" },
                        { QuickplayTextKey.StayInLobby, "로비에 남기" },
                        { QuickplayTextKey.MatchEndedCountdown, "경기 종료. {0}초 후 새 로비를 찾습니다..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "호스트가 로비를 닫았습니다. {0}초 후 새 로비를 찾습니다..." },
                        { QuickplayTextKey.TimedOutCountdown, "호스트 연결 시간 초과. {0}초 후 새 로비를 찾습니다..." },
                        { QuickplayTextKey.RulesClassic, "클래식" },
                        { QuickplayTextKey.RulesProGolf, "프로 골프" },
                        { QuickplayTextKey.RulesCustom, "커스텀" },
                        { QuickplayTextKey.HoleProgress, "{0}/{1}홀" },
                        { QuickplayTextKey.DrivingRange, "연습장" }
                    }
                },
                {
                    "ms", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Main Pantas" },
                        { QuickplayTextKey.FindNewMatch, "Cari Perlawanan" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Menunggu sambungan sebelumnya selesai..." },
                        { QuickplayTextKey.Searching, "Mencari lobi..." },
                        { QuickplayTextKey.MeasuringLatency, "Mengukur kependaman..." },
                        { QuickplayTextKey.Joining, "Menyertai \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Menyertai \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} pemain" },
                        { QuickplayTextKey.NoLobbiesFound, "Tiada lobi awam yang tersedia ditemui." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Tiada lobi awam yang sepadan dengan penapis anda ({0} ditapis)." },
                        { QuickplayTextKey.CouldNotJoin, "Tidak dapat menyertai lobi yang tersedia." },
                        { QuickplayTextKey.SearchError, "Ralat berlaku semasa mencari lobi." },
                        { QuickplayTextKey.BrowseLobbies, "Semak Lobi" },
                        { QuickplayTextKey.HostGame, "Hos Permainan" },
                        { QuickplayTextKey.KeepSearching, "Terus Mencari" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Belum ada lobi tersedia. Mencari semula dalam {0}s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Tiada lobi sepadan dengan penapis anda ({1} ditapis). Mencari semula dalam {0}s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Tidak dapat menyertai lobi yang tersedia. Mencari semula dalam {0}s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Lobi berkurang kepada {0} pemain. Mencari lobi baharu dalam {1}s..." },
                        { QuickplayTextKey.FindNow, "Cari Sekarang" },
                        { QuickplayTextKey.StayInLobby, "Kekal di Lobi" },
                        { QuickplayTextKey.MatchEndedCountdown, "Perlawanan tamat. Mencari lobi baharu dalam {0}s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Hos menutup lobi. Mencari lobi baharu dalam {0}s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Sambungan ke hos tamat masa. Mencari lobi baharu dalam {0}s..." },
                        { QuickplayTextKey.RulesClassic, "Klasik" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Tersuai" },
                        { QuickplayTextKey.HoleProgress, "Lubang {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Driving Range" }
                    }
                },
                {
                    "pl", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Szybka gra" },
                        { QuickplayTextKey.FindNewMatch, "Znajdź mecz" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Oczekiwanie na zakończenie poprzedniego połączenia..." },
                        { QuickplayTextKey.Searching, "Szukanie lobby..." },
                        { QuickplayTextKey.MeasuringLatency, "Pomiar opóźnienia..." },
                        { QuickplayTextKey.Joining, "Dołączanie do „{0}”..." },
                        { QuickplayTextKey.JoiningAttempt, "Dołączanie do „{0}” ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} graczy" },
                        { QuickplayTextKey.NoLobbiesFound, "Nie znaleziono dostępnych publicznych lobby." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Żadne publiczne lobby nie pasuje do filtrów ({0} odfiltrowano)." },
                        { QuickplayTextKey.CouldNotJoin, "Nie udało się dołączyć do dostępnego lobby." },
                        { QuickplayTextKey.SearchError, "Wystąpił błąd podczas wyszukiwania lobby." },
                        { QuickplayTextKey.BrowseLobbies, "Przeglądaj lobby" },
                        { QuickplayTextKey.HostGame, "Załóż grę" },
                        { QuickplayTextKey.KeepSearching, "Szukaj dalej" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Brak dostępnych lobby. Ponowne wyszukiwanie za {0} s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Żadne lobby nie pasuje do filtrów ({1} odfiltrowano). Ponowne wyszukiwanie za {0} s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Nie udało się dołączyć do dostępnego lobby. Ponowne wyszukiwanie za {0} s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Liczba graczy w lobby spadła do {0}. Szukanie nowego lobby za {1} s..." },
                        { QuickplayTextKey.FindNow, "Szukaj teraz" },
                        { QuickplayTextKey.StayInLobby, "Zostań w lobby" },
                        { QuickplayTextKey.MatchEndedCountdown, "Mecz zakończony. Szukanie nowego lobby za {0} s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Host zamknął lobby. Szukanie nowego lobby za {0} s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Upłynął limit czasu połączenia z hostem. Nowe lobby za {0} s..." },
                        { QuickplayTextKey.RulesClassic, "Klasyczny" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Własny" },
                        { QuickplayTextKey.HoleProgress, "Dołek {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Strzelnica" }
                    }
                },
                {
                    "pt-BR", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Partida rápida" },
                        { QuickplayTextKey.FindNewMatch, "Buscar partida" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Aguardando o término da conexão anterior..." },
                        { QuickplayTextKey.Searching, "Procurando um lobby..." },
                        { QuickplayTextKey.MeasuringLatency, "Medindo latência..." },
                        { QuickplayTextKey.Joining, "Entrando em \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Entrando em \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} jogadores" },
                        { QuickplayTextKey.NoLobbiesFound, "Nenhum lobby público disponível encontrado." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Nenhum lobby público corresponde aos seus filtros ({0} filtrados)." },
                        { QuickplayTextKey.CouldNotJoin, "Não foi possível entrar em um lobby disponível." },
                        { QuickplayTextKey.SearchError, "Ocorreu um erro ao procurar um lobby." },
                        { QuickplayTextKey.BrowseLobbies, "Ver lobbies" },
                        { QuickplayTextKey.HostGame, "Criar sala" },
                        { QuickplayTextKey.KeepSearching, "Continuar buscando" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Nenhum lobby disponível ainda. Buscando novamente em {0}s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Nenhum lobby corresponde aos seus filtros ({1} filtrados). Buscando novamente em {0}s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Não foi possível entrar em um lobby disponível. Buscando novamente em {0}s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "O lobby caiu para {0} jogadores. Buscando novo lobby em {1}s..." },
                        { QuickplayTextKey.FindNow, "Buscar agora" },
                        { QuickplayTextKey.StayInLobby, "Ficar no lobby" },
                        { QuickplayTextKey.MatchEndedCountdown, "Partida encerrada. Buscando novo lobby em {0}s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "O host fechou o lobby. Buscando novo lobby em {0}s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Tempo esgotado na conexão com o host. Novo lobby em {0}s..." },
                        { QuickplayTextKey.RulesClassic, "Clássico" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Personal." },
                        { QuickplayTextKey.HoleProgress, "Buraco {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Área de treino" }
                    }
                },
                {
                    "ru", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Быстрая игра" },
                        { QuickplayTextKey.FindNewMatch, "Найти матч" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Ожидание завершения предыдущего подключения..." },
                        { QuickplayTextKey.Searching, "Поиск лобби..." },
                        { QuickplayTextKey.MeasuringLatency, "Проверка задержки..." },
                        { QuickplayTextKey.Joining, "Вход в «{0}»..." },
                        { QuickplayTextKey.JoiningAttempt, "Вход в «{0}» ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} игр." },
                        { QuickplayTextKey.NoLobbiesFound, "Доступных открытых лобби не найдено." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Нет открытых лобби, подходящих под фильтры (скрыто: {0})." },
                        { QuickplayTextKey.CouldNotJoin, "Не удалось подключиться к доступному лобби." },
                        { QuickplayTextKey.SearchError, "Произошла ошибка при поиске лобби." },
                        { QuickplayTextKey.BrowseLobbies, "Список лобби" },
                        { QuickplayTextKey.HostGame, "Создать игру" },
                        { QuickplayTextKey.KeepSearching, "Искать дальше" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Подходящих лобби пока нет. Повторный поиск через {0} с..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Нет лобби по вашим фильтрам (скрыто: {1}). Повторный поиск через {0} с..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Не удалось подключиться к доступному лобби. Повторный поиск через {0} с..." },
                        { QuickplayTextKey.LowPopulationCountdown, "В лобби осталось {0} игр. Поиск нового лобби через {1} с..." },
                        { QuickplayTextKey.FindNow, "Найти сейчас" },
                        { QuickplayTextKey.StayInLobby, "Остаться в лобби" },
                        { QuickplayTextKey.MatchEndedCountdown, "Матч завершён. Поиск нового лобби через {0} с..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Хост закрыл лобби. Поиск нового лобби через {0} с..." },
                        { QuickplayTextKey.TimedOutCountdown, "Превышено время ожидания хоста. Новое лобби через {0} с..." },
                        { QuickplayTextKey.RulesClassic, "Классика" },
                        { QuickplayTextKey.RulesProGolf, "Про-гольф" },
                        { QuickplayTextKey.RulesCustom, "Свои правила" },
                        { QuickplayTextKey.HoleProgress, "Лунка {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Тренировка" }
                    }
                },
                {
                    "es-419", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Partida rápida" },
                        { QuickplayTextKey.FindNewMatch, "Buscar partida" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Esperando a que finalice la conexión anterior..." },
                        { QuickplayTextKey.Searching, "Buscando una sala..." },
                        { QuickplayTextKey.MeasuringLatency, "Midiendo latencia..." },
                        { QuickplayTextKey.Joining, "Uniéndose a \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Uniéndose a \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} jugadores" },
                        { QuickplayTextKey.NoLobbiesFound, "No se encontraron salas públicas disponibles." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Ninguna sala pública coincide con tus filtros ({0} filtradas)." },
                        { QuickplayTextKey.CouldNotJoin, "No se pudo unir a una sala disponible." },
                        { QuickplayTextKey.SearchError, "Ocurrió un error al buscar una sala." },
                        { QuickplayTextKey.BrowseLobbies, "Explorar salas" },
                        { QuickplayTextKey.HostGame, "Crear partida" },
                        { QuickplayTextKey.KeepSearching, "Seguir buscando" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Aún no hay salas disponibles. Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Ninguna sala coincide con tus filtros ({1} filtradas). Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "No se pudo unir a una sala disponible. Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "La sala bajó a {0} jugadores. Buscando nueva sala en {1} s..." },
                        { QuickplayTextKey.FindNow, "Buscar ahora" },
                        { QuickplayTextKey.StayInLobby, "Quedarse en la sala" },
                        { QuickplayTextKey.MatchEndedCountdown, "Partida terminada. Buscando nueva sala en {0} s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "El anfitrión cerró la sala. Buscando nueva sala en {0} s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Se agotó la conexión con el anfitrión. Nueva sala en {0} s..." },
                        { QuickplayTextKey.RulesClassic, "Clásico" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Personal." },
                        { QuickplayTextKey.HoleProgress, "Hoyo {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Práctica" }
                    }
                },
                {
                    "es-ES", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Partida rápida" },
                        { QuickplayTextKey.FindNewMatch, "Buscar partida" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Esperando a que finalice la conexión anterior..." },
                        { QuickplayTextKey.Searching, "Buscando una sala..." },
                        { QuickplayTextKey.MeasuringLatency, "Midiendo latencia..." },
                        { QuickplayTextKey.Joining, "Uniéndote a «{0}»..." },
                        { QuickplayTextKey.JoiningAttempt, "Uniéndote a «{0}» ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} jugadores" },
                        { QuickplayTextKey.NoLobbiesFound, "No se han encontrado salas públicas disponibles." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Ninguna sala pública coincide con tus filtros ({0} filtradas)." },
                        { QuickplayTextKey.CouldNotJoin, "No se ha podido unir a una sala disponible." },
                        { QuickplayTextKey.SearchError, "Se ha producido un error al buscar una sala." },
                        { QuickplayTextKey.BrowseLobbies, "Explorar salas" },
                        { QuickplayTextKey.HostGame, "Crear partida" },
                        { QuickplayTextKey.KeepSearching, "Seguir buscando" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Aún no hay salas disponibles. Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Ninguna sala coincide con tus filtros ({1} filtradas). Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "No se pudo unir a una sala disponible. Buscando de nuevo en {0} s..." },
                        { QuickplayTextKey.LowPopulationCountdown, "La sala bajó a {0} jugadores. Buscando nueva sala en {1} s..." },
                        { QuickplayTextKey.FindNow, "Buscar ahora" },
                        { QuickplayTextKey.StayInLobby, "Quedarse en la sala" },
                        { QuickplayTextKey.MatchEndedCountdown, "Partida finalizada. Buscando nueva sala en {0} s..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "El anfitrión cerró la sala. Buscando nueva sala en {0} s..." },
                        { QuickplayTextKey.TimedOutCountdown, "Tiempo de conexión con el anfitrión agotado. Nueva sala en {0} s..." },
                        { QuickplayTextKey.RulesClassic, "Clásico" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Personal." },
                        { QuickplayTextKey.HoleProgress, "Hoyo {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Prácticas" }
                    }
                },
                {
                    "th", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "เล่นด่วน" },
                        { QuickplayTextKey.FindNewMatch, "หาแมตช์ใหม่" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "กำลังรอให้การเชื่อมต่อก่อนหน้าสิ้นสุด..." },
                        { QuickplayTextKey.Searching, "กำลังค้นหาล็อบบี้..." },
                        { QuickplayTextKey.MeasuringLatency, "กำลังวัดค่าปิง..." },
                        { QuickplayTextKey.Joining, "กำลังเข้าร่วม \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "กำลังเข้าร่วม \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} คน" },
                        { QuickplayTextKey.NoLobbiesFound, "ไม่พบล็อบบี้สาธารณะที่ว่าง" },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "ไม่พบล็อบบี้สาธารณะที่ตรงกับตัวกรองของคุณ (กรองออก {0} ห้อง)" },
                        { QuickplayTextKey.CouldNotJoin, "ไม่สามารถเข้าร่วมล็อบบี้ที่ว่างได้" },
                        { QuickplayTextKey.SearchError, "เกิดข้อผิดพลาดขณะค้นหาล็อบบี้" },
                        { QuickplayTextKey.BrowseLobbies, "ดูล็อบบี้ทั้งหมด" },
                        { QuickplayTextKey.HostGame, "สร้างห้อง" },
                        { QuickplayTextKey.KeepSearching, "ค้นหาต่อ" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "ยังไม่มีล็อบบี้ที่ว่าง ค้นหาอีกครั้งใน {0} วิ..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "ไม่มีล็อบบี้ที่ตรงกับตัวกรอง (กรองออก {1} ห้อง) ค้นหาอีกครั้งใน {0} วิ..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "ไม่สามารถเข้าร่วมล็อบบี้ที่ว่างได้ ค้นหาอีกครั้งใน {0} วิ..." },
                        { QuickplayTextKey.LowPopulationCountdown, "ผู้เล่นในล็อบบี้ลดเหลือ {0} คน กำลังหาล็อบบี้ใหม่ใน {1} วิ..." },
                        { QuickplayTextKey.FindNow, "ค้นหาเลย" },
                        { QuickplayTextKey.StayInLobby, "อยู่ในล็อบบี้ต่อ" },
                        { QuickplayTextKey.MatchEndedCountdown, "จบแมตช์แล้ว กำลังหาล็อบบี้ใหม่ใน {0} วิ..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "โฮสต์ปิดล็อบบี้แล้ว กำลังหาล็อบบี้ใหม่ใน {0} วิ..." },
                        { QuickplayTextKey.TimedOutCountdown, "หมดเวลาเชื่อมต่อกับโฮสต์ กำลังหาล็อบบี้ใหม่ใน {0} วิ..." },
                        { QuickplayTextKey.RulesClassic, "คลาสสิก" },
                        { QuickplayTextKey.RulesProGolf, "โปรกอล์ฟ" },
                        { QuickplayTextKey.RulesCustom, "กำหนดเอง" },
                        { QuickplayTextKey.HoleProgress, "หลุม {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "สนามซ้อม" }
                    }
                },
                {
                    "tr", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Hızlı Oyun" },
                        { QuickplayTextKey.FindNewMatch, "Yeni Maç Bul" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Önceki bağlantının sonlanması bekleniyor..." },
                        { QuickplayTextKey.Searching, "Lobi aranıyor..." },
                        { QuickplayTextKey.MeasuringLatency, "Gecikme ölçülüyor..." },
                        { QuickplayTextKey.Joining, "\"{0}\" lobisine katılınıyor..." },
                        { QuickplayTextKey.JoiningAttempt, "\"{0}\" lobisine katılınıyor ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} oyuncu" },
                        { QuickplayTextKey.NoLobbiesFound, "Uygun herkese açık lobi bulunamadı." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Filtrelerinize uyan herkese açık lobi bulunamadı ({0} elendi)." },
                        { QuickplayTextKey.CouldNotJoin, "Uygun bir lobiye katılınamadı." },
                        { QuickplayTextKey.SearchError, "Lobi aranırken bir hata oluştu." },
                        { QuickplayTextKey.BrowseLobbies, "Lobilere Göz At" },
                        { QuickplayTextKey.HostGame, "Oyun Kur" },
                        { QuickplayTextKey.KeepSearching, "Aramaya Devam Et" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Henüz uygun lobi yok. {0} sn içinde tekrar aranacak..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Filtrelerinize uyan lobi yok ({1} elendi). {0} sn içinde tekrar aranacak..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Uygun bir lobiye katılınamadı. {0} sn içinde tekrar aranacak..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Lobi {0} oyuncuya düştü. {1} sn içinde yeni lobi aranacak..." },
                        { QuickplayTextKey.FindNow, "Şimdi Bul" },
                        { QuickplayTextKey.StayInLobby, "Lobide Kal" },
                        { QuickplayTextKey.MatchEndedCountdown, "Maç bitti. {0} sn içinde yeni lobi aranacak..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Kurucu lobiyi kapattı. {0} sn içinde yeni lobi aranacak..." },
                        { QuickplayTextKey.TimedOutCountdown, "Kurucu bağlantısı zaman aşımına uğradı. {0} sn içinde yeni lobi aranacak..." },
                        { QuickplayTextKey.RulesClassic, "Klasik" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Özel" },
                        { QuickplayTextKey.HoleProgress, "Delik {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Antrenman" }
                    }
                },
                {
                    "uk", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Швидка гра" },
                        { QuickplayTextKey.FindNewMatch, "Знайти матч" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Очікування завершення попереднього з'єднання..." },
                        { QuickplayTextKey.Searching, "Пошук лобі..." },
                        { QuickplayTextKey.MeasuringLatency, "Вимірювання затримки..." },
                        { QuickplayTextKey.Joining, "Приєднання до «{0}»..." },
                        { QuickplayTextKey.JoiningAttempt, "Приєднання до «{0}» ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} грав." },
                        { QuickplayTextKey.NoLobbiesFound, "Доступних відкритих лобі не знайдено." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Немає відкритих лобі, що відповідають фільтрам (відфільтровано: {0})." },
                        { QuickplayTextKey.CouldNotJoin, "Не вдалося приєднатися до доступного лобі." },
                        { QuickplayTextKey.SearchError, "Сталася помилка під час пошуку лобі." },
                        { QuickplayTextKey.BrowseLobbies, "Переглянути лобі" },
                        { QuickplayTextKey.HostGame, "Створити гру" },
                        { QuickplayTextKey.KeepSearching, "Шукати далі" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Доступних лобі поки немає. Повторний пошук через {0} с..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Немає лобі за вашими фільтрами (відфільтровано: {1}). Повторний пошук через {0} с..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Не вдалося приєднатися до доступного лобі. Повторний пошук через {0} с..." },
                        { QuickplayTextKey.LowPopulationCountdown, "У лобі залишилося {0} грав. Пошук нового лобі через {1} с..." },
                        { QuickplayTextKey.FindNow, "Знайти зараз" },
                        { QuickplayTextKey.StayInLobby, "Залишитися в лобі" },
                        { QuickplayTextKey.MatchEndedCountdown, "Матч завершено. Пошук нового лобі через {0} с..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Хост закрив лобі. Пошук нового лобі через {0} с..." },
                        { QuickplayTextKey.TimedOutCountdown, "Час з'єднання з хостом вичерпано. Нове лобі через {0} с..." },
                        { QuickplayTextKey.RulesClassic, "Класика" },
                        { QuickplayTextKey.RulesProGolf, "Про-гольф" },
                        { QuickplayTextKey.RulesCustom, "Свої правила" },
                        { QuickplayTextKey.HoleProgress, "Лунка {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Тренування" }
                    }
                },
                {
                    "vi", new Dictionary<QuickplayTextKey, string>
                    {
                        { QuickplayTextKey.Quickplay, "Chơi nhanh" },
                        { QuickplayTextKey.FindNewMatch, "Tìm trận mới" },
                        { QuickplayTextKey.WaitingForPreviousConnection, "Đang chờ kết nối trước đó kết thúc..." },
                        { QuickplayTextKey.Searching, "Đang tìm phòng..." },
                        { QuickplayTextKey.MeasuringLatency, "Đang đo độ trễ..." },
                        { QuickplayTextKey.Joining, "Đang vào \"{0}\"..." },
                        { QuickplayTextKey.JoiningAttempt, "Đang vào \"{0}\" ({1}/{2})..." },
                        { QuickplayTextKey.PlayersCount, "{0}/{1} người chơi" },
                        { QuickplayTextKey.NoLobbiesFound, "Không tìm thấy phòng công khai nào." },
                        { QuickplayTextKey.NoLobbiesMatchedFilters, "Không có phòng công khai nào khớp bộ lọc của bạn (đã lọc {0})." },
                        { QuickplayTextKey.CouldNotJoin, "Không thể tham gia phòng khả dụng." },
                        { QuickplayTextKey.SearchError, "Đã xảy ra lỗi khi tìm phòng." },
                        { QuickplayTextKey.BrowseLobbies, "Duyệt phòng" },
                        { QuickplayTextKey.HostGame, "Tạo phòng" },
                        { QuickplayTextKey.KeepSearching, "Tiếp tục tìm" },
                        { QuickplayTextKey.KeepSearchingNoLobbiesCountdown, "Chưa có phòng khả dụng. Tìm lại sau {0} giây..." },
                        { QuickplayTextKey.KeepSearchingFilteredCountdown, "Không có phòng khớp bộ lọc của bạn (đã lọc {1}). Tìm lại sau {0} giây..." },
                        { QuickplayTextKey.KeepSearchingJoinFailedCountdown, "Không thể tham gia phòng khả dụng. Tìm lại sau {0} giây..." },
                        { QuickplayTextKey.LowPopulationCountdown, "Phòng giảm còn {0} người chơi. Tìm phòng mới sau {1} giây..." },
                        { QuickplayTextKey.FindNow, "Tìm ngay" },
                        { QuickplayTextKey.StayInLobby, "Ở lại phòng" },
                        { QuickplayTextKey.MatchEndedCountdown, "Trận đấu kết thúc. Tìm phòng mới sau {0} giây..." },
                        { QuickplayTextKey.LobbyClosedCountdown, "Chủ phòng đã đóng phòng. Tìm phòng mới sau {0} giây..." },
                        { QuickplayTextKey.TimedOutCountdown, "Hết thời gian kết nối chủ phòng. Tìm phòng mới sau {0} giây..." },
                        { QuickplayTextKey.RulesClassic, "Cổ điển" },
                        { QuickplayTextKey.RulesProGolf, "Pro Golf" },
                        { QuickplayTextKey.RulesCustom, "Tùy chỉnh" },
                        { QuickplayTextKey.HoleProgress, "Lỗ {0}/{1}" },
                        { QuickplayTextKey.DrivingRange, "Sân tập" }
                    }
                }
            };

        private static string _cachedLocaleCode;
        private static Dictionary<QuickplayTextKey, string> _cachedTable;

        internal static void InvalidateCache()
        {
            _cachedLocaleCode = null;
            _cachedTable = null;
        }

        internal static string Get(QuickplayTextKey key)
        {
            string localeCode = GetCurrentLocaleCode();
            Dictionary<QuickplayTextKey, string> table = _cachedTable;
            if (table == null || !string.Equals(_cachedLocaleCode, localeCode, StringComparison.Ordinal))
            {
                _cachedLocaleCode = localeCode;
                table = ResolveTable(localeCode);
                _cachedTable = table;
            }

            string value;
            if (table != null && table.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }

            return English.TryGetValue(key, out value) ? value : key.ToString();
        }

        internal static string Format(QuickplayTextKey key, params object[] args)
        {
            string template = Get(key);
            if (args == null || args.Length == 0)
            {
                return template;
            }

            try
            {
                return string.Format(template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }

        private static string GetCurrentLocaleCode()
        {
            try
            {
                Locale locale = LocalizationSettings.SelectedLocale;
                if (locale != null && !string.IsNullOrEmpty(locale.Identifier.Code))
                {
                    return locale.Identifier.Code;
                }
            }
            catch (Exception)
            {
            }

            return "en";
        }

        private static Dictionary<QuickplayTextKey, string> ResolveTable(string localeCode)
        {
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                return English;
            }

            Dictionary<QuickplayTextKey, string> exact;
            if (Tables.TryGetValue(localeCode, out exact))
            {
                return exact;
            }

            int dashIndex = localeCode.IndexOf('-');
            if (dashIndex > 0)
            {
                string baseCode = localeCode.Substring(0, dashIndex);
                if (Tables.TryGetValue(baseCode, out exact))
                {
                    return exact;
                }

                if (string.Equals(baseCode, "zh", StringComparison.OrdinalIgnoreCase))
                {
                    bool isTraditional = localeCode.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0
                        || localeCode.IndexOf("HK", StringComparison.OrdinalIgnoreCase) >= 0
                        || localeCode.IndexOf("MO", StringComparison.OrdinalIgnoreCase) >= 0
                        || localeCode.IndexOf("TW", StringComparison.OrdinalIgnoreCase) >= 0;
                    return Tables[isTraditional ? "zh-TW" : "zh-CN"];
                }

                if (string.Equals(baseCode, "es", StringComparison.OrdinalIgnoreCase))
                {
                    return Tables["es-ES"];
                }

                if (string.Equals(baseCode, "pt", StringComparison.OrdinalIgnoreCase))
                {
                    return Tables["pt-BR"];
                }
            }
            else
            {
                if (string.Equals(localeCode, "zh", StringComparison.OrdinalIgnoreCase))
                {
                    return Tables["zh-CN"];
                }

                if (string.Equals(localeCode, "es", StringComparison.OrdinalIgnoreCase))
                {
                    return Tables["es-ES"];
                }

                if (string.Equals(localeCode, "pt", StringComparison.OrdinalIgnoreCase))
                {
                    return Tables["pt-BR"];
                }
            }

            return English;
        }
    }
}

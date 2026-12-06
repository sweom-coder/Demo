package app.webmailnotifier.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.URLEncoder

/** 첨부파일 저장 이름: 한글 파일명이 '.bin' 으로 바뀌던 문제(공단 웹메일, 2026-12-04). */
class FileNamesTest {
    private val want = "네메시스 취약점_조치계획_v2.0.pptx"
    private val utf8Pct = URLEncoder.encode(want, "UTF-8").replace("+", "%20")
    private val eucKrPct = URLEncoder.encode(want, "EUC-KR").replace("+", "%20")

    @Test fun percent_encoded_utf8_in_filename() =
        assertEquals(want, FileNames.choose("https://m/down.do?id=1", "attachment; filename=\"$utf8Pct\"", null))

    @Test fun urlencoder_style_plus_as_space() =
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=" + URLEncoder.encode(want, "UTF-8"), null))

    @Test fun percent_encoded_euc_kr() =
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"$eucKrPct\"", null))

    @Test fun rfc5987_filename_star() =
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"download.bin\"; filename*=UTF-8''$utf8Pct", null))

    @Test fun rfc2047_base64() {
        val b64 = java.util.Base64.getEncoder().encodeToString(want.toByteArray(Charsets.UTF_8))
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"=?UTF-8?B?$b64?=\"", null))
    }

    @Test fun raw_utf8_bytes_read_as_latin1() {
        val garbled = String(want.toByteArray(Charsets.UTF_8), Charsets.ISO_8859_1)
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"$garbled\"", null))
    }

    @Test fun raw_euc_kr_bytes_read_as_latin1() {
        val garbled = String(want.toByteArray(charset("EUC-KR")), Charsets.ISO_8859_1)
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"$garbled\"", null))
    }

    @Test fun no_disposition_uses_link_text_without_size() =
        assertEquals(want, FileNames.choose("https://m/down.do?id=1", null, "네메시스 취약점_조치계획_v2.0.pptx (60.38KB)"))

    @Test fun disposition_without_extension_falls_back_to_link_text() =
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"네메시스 취약점_조치계획_v2.0\"", "$want (60.38KB)"))

    @Test fun bin_from_server_replaced_by_link_text() =
        assertEquals(want, FileNames.choose("https://m/down.do", "attachment; filename=\"download.bin\"", "$want (60.38KB)"))

    @Test fun filename_in_url_parameter() =
        assertEquals("네메시스 실시율(`26.12.03).xlsx",
            FileNames.choose("https://m/down.do?seq=3&fileName=" + URLEncoder.encode("네메시스 실시율(`26.12.03).xlsx", "UTF-8"), null, null))

    @Test fun plain_ascii_name_unchanged() =
        assertEquals("report.pdf", FileNames.choose("https://m/x", "attachment; filename=report.pdf", null))

    @Test fun version_number_is_not_an_extension() {
        assertFalse(FileNames.hasExt("조치계획_v2.0"))
        assertTrue(FileNames.hasExt("조치계획_v2.0.pptx"))
    }

    @Test fun server_script_path_is_not_a_filename() =
        assertEquals("첨부파일", FileNames.choose("https://webmail.kotsa.or.kr/mail/down.do?id=1", null, null))

    @Test fun unsafe_characters_removed() =
        assertEquals("a_b_c.pdf", FileNames.sanitize("a/b:c.pdf"))
}

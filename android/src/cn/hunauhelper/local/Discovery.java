package cn.hunauhelper.local;

import java.io.IOException;
import java.io.InputStream;
import java.net.CookieHandler;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLConnection;
import javax.net.ssl.HttpsURLConnection;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** No process-default network, cookies, redirects or WebView state in these probes. */
final class Discovery {
    private static final String PRIMARY = "http://1.2.3.4/";
    private static final String SECONDARY = "http://www.msftconnecttest.com/connecttest.txt";
    private static final String[] HTTPS = {
        "https://www.baidu.com/robots.txt", "https://www.bing.com/robots.txt"
    };
    private static final Pattern AGENT = Pattern.compile("(?im)^[ \\t]*user-agent[ \\t]*:[ \\t]*[^\\s<>]+");
    private static final int LIMIT = 32 * 1024;
    private static final int TIMEOUT_MS = 2200;
    private static final Pattern SCRIPT = Pattern.compile(
            "(?i)\\blocation\\s*(?:(?:\\.\\s*href\\s*)?=|\\.\\s*replace\\s*\\()"
            + "\\s*(['\"])(https?://[^\\s'\"<>]+)\\1\\s*(?=[;)}<]|$)");
    private static final Pattern META = Pattern.compile("(?i)<meta\\s[^<>]*>");
    private static final Pattern REFRESH = Pattern.compile(
            "(?i)\\shttp-equiv\\s*=\\s*['\"]?refresh(?=['\"\\s>])");
    private static final Pattern CONTENT = Pattern.compile(
            "(?i)\\scontent\\s*=\\s*(?:['\"]\\s*)?[0-9]+\\s*;\\s*url\\s*=\\s*['\"]?"
            + "(https?://[^\\s'\"<>]+)");

    private Discovery() {}

    interface Opener { URLConnection open(URL url) throws IOException; }
    static final class Result {
        final String entry;
        final boolean online;
        private Result(String entry, boolean online) { this.entry=entry; this.online=online; }
    }
    static final Result UNKNOWN = new Result(null,false);
    private static final Result BLOCKED = new Result(null,false);
    static final Result PROOF = new Result(null,true);

    // A fresh school redirect takes priority. Do not fetch a new 1.2.3.4 token
    // while the user or the SSO callback is still working on the existing one.
    static Result inspect(Opener wifi, boolean seekingEntry, boolean alternate) {
        if (wifi == null || Thread.currentThread().isInterrupted()) return UNKNOWN;
        if (seekingEntry) {
            Result primary = request(wifi, PRIMARY, false);
            if (primary.entry != null) return primary;
            Result secondary = request(wifi, SECONDARY, false);
            if (secondary.entry != null || secondary == BLOCKED) return secondary;
            if (primary == BLOCKED) return BLOCKED;
        }
        int first = alternate ? 1 : 0;
        if (!request(wifi, HTTPS[first], true).online &&
                !request(wifi, HTTPS[1-first], true).online) return UNKNOWN;
        if (!seekingEntry) {
            Result check = request(wifi, SECONDARY, false);
            if (check.entry != null || check == BLOCKED) return check;
        }
        return Thread.currentThread().isInterrupted() ? UNKNOWN : PROOF;
    }

    private static Result request(Opener wifi, String probe, boolean secure) {
        HttpURLConnection connection = null;
        try {
            // Do not inherit a process-wide cookie jar or change its settings.
            if (Thread.currentThread().isInterrupted() || CookieHandler.getDefault() != null) return UNKNOWN;
            long start = System.nanoTime();
            connection = (HttpURLConnection) wifi.open(new URL(probe));
            if (secure && !(connection instanceof HttpsURLConnection)) return UNKNOWN;
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setAllowUserInteraction(false);
            connection.setConnectTimeout(TIMEOUT_MS);
            connection.setReadTimeout(TIMEOUT_MS);
            connection.setRequestProperty("Accept-Encoding", "identity");
            connection.setRequestProperty("Connection", "close");
            connection.setRequestProperty("Cache-Control", "no-cache, no-store");
            int code = connection.getResponseCode();
            if (code != 200) {
                if (secure) return UNKNOWN;
                String url = parse(code, connection.getHeaderField("Location"), null);
                if (url != null) return new Result(url,false);
                return (code >= 300 && code < 400) || code == 511 ? BLOCKED : UNKNOWN;
            }
            int length = connection.getContentLength();
            if (!secure && length > LIMIT) return UNKNOWN;
            byte[] buffer = new byte[secure ? 4096 : LIMIT];
            int size = 0;
            try (InputStream in = connection.getInputStream()) {
                while (size < buffer.length) {
                    if (Thread.currentThread().isInterrupted()
                            || System.nanoTime() - start > 2L * TIMEOUT_MS * 1_000_000L) return UNKNOWN;
                    int n = in.read(buffer, size, buffer.length - size);
                    if (n < 0) break;
                    size += n;
                }
            }
            String body = new String(buffer, 0, size, StandardCharsets.UTF_8);
            if (secure) {
                // Default TLS verification plus an expected plaintext response, never just HTTP 200.
                return body.indexOf('<') < 0 && AGENT.matcher(body).find() ? PROOF : UNKNOWN;
            }
            if (size == LIMIT && length != LIMIT) return UNKNOWN;
            String url = parse(code, null, body);
            if (url != null) return new Result(url,false);
            return SECONDARY.equals(probe) && !"Microsoft Connect Test".equals(body.trim()) ? BLOCKED : UNKNOWN;
        } catch (IOException | SecurityException unavailable) {
            return UNKNOWN;
        } finally {
            if (connection != null) connection.disconnect();
        }
    }

    static String parse(int code, String location, String body) {
        if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308) {
            if (location == null || location.length() > 4096
                    || location.indexOf('\r') >= 0 || location.indexOf('\n') >= 0) return null;
            return destination(location.trim());
        }
        if (code != 200 || body == null || body.length() > LIMIT
                || body.getBytes(StandardCharsets.UTF_8).length > LIMIT) return null;

        // Extract only literal destinations. No JavaScript or markup is run.
        Matcher script = SCRIPT.matcher(body);
        if (script.find()) return destination(script.group(2));
        Matcher meta = META.matcher(body);
        while (meta.find()) {
            String tag = meta.group();
            Matcher content = CONTENT.matcher(tag);
            if (REFRESH.matcher(tag).find() && content.find()) {
                return destination(content.group(1).replace("&amp;", "&")
                        .replace("&#38;", "&").replace("&#x26;", "&"));
            }
        }
        return null;
    }

    private static String destination(String url) {
        if (PRIMARY.equals(url) || SECONDARY.equals(url)) return null;
        return PortalRules.allowed(url) ? url : null;
    }
}

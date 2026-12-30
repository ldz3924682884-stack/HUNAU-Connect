package cn.hunauhelper.local;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.net.URLConnection;
import java.nio.charset.StandardCharsets;
import java.security.cert.Certificate;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Objects;
import javax.net.ssl.HttpsURLConnection;

/** Runs entirely in memory. No Android runtime, real connections, or JVM assertion flag required. */
public final class ReconnectTest {
    private static final String PRIMARY = "http://1.2.3.4/";
    private static final String MSFT = "http://www.msftconnecttest.com/connecttest.txt";
    private static final String BAIDU = "https://www.baidu.com/robots.txt";
    private static final String BING = "https://www.bing.com/robots.txt";
    private static final String GATEWAY = "http://10.0.0.1/eportal/login_sso.jsp";
    private static final String OTHER = "https://outside.invalid/login";
    private static final String ROBOTS = "# Example\r\nUser-agent: *\r\nDisallow: /private/\r\n";
    private static final Reply PROOF = plain(ROBOTS);
    private static final Reply CONNECT = plain("Microsoft Connect Test");
    private static final Reply PORTAL = redirect(GATEWAY);
    private static final Reply TIMEOUT = null;
    private static int cases;

    private static final class Reply {
        final int code;
        final String location, type;
        final byte[] body;
        Reply(int code, String location, String type, String text) {
            this.code = code;
            this.location = location;
            this.type = type;
            this.body = text.getBytes(StandardCharsets.UTF_8);
        }
        String header(String name) {
            if ("Location".equalsIgnoreCase(name)) return location;
            if ("Content-Type".equalsIgnoreCase(name)) return type;
            if ("Content-Length".equalsIgnoreCase(name)) return Integer.toString(body.length);
            return null;
        }
        int respond(HttpURLConnection request) {
            if (request.getInstanceFollowRedirects() || request.getUseCaches()) {
                throw new AssertionError("Probe must disable redirects and caching for " + request.getURL());
            }
            return code;
        }
    }

    private static Reply plain(String body) {
        return new Reply(200, null, "text/plain; charset=utf-8", body);
    }
    private static Reply redirect(String location) {
        return new Reply(302, location, "text/html", "");
    }

    private static final class Wifi implements Discovery.Opener {
        final Reply primary, microsoft, baidu, bing;
        final List<String> calls = new ArrayList<>();

        Wifi(Reply primary, Reply microsoft, Reply baidu, Reply bing) {
            this.primary = primary;
            this.microsoft = microsoft;
            this.baidu = baidu;
            this.bing = bing;
        }

        @Override public URLConnection open(URL url) throws IOException {
            String key = url.toExternalForm().split("\\?", 2)[0];
            calls.add(key);
            final Reply reply;
            switch (key) {
                case PRIMARY: reply = primary; break;
                case MSFT: reply = microsoft; break;
                case BAIDU: reply = baidu; break;
                case BING: reply = bing; break;
                default: throw new AssertionError("Unexpected probe or followed redirect " + key);
            }
            if (reply == TIMEOUT) throw new SocketTimeoutException("Synthetic timeout");
            if ("https".equals(url.getProtocol())) {
                return new HttpsURLConnection(url) {
                    public int getResponseCode() { return reply.respond(this); }
                    public String getHeaderField(String name) { return reply.header(name); }
                    public InputStream getInputStream() { return new ByteArrayInputStream(reply.body); }
                    public String getCipherSuite() { return "TLS_AES_128_GCM_SHA256"; }
                    public Certificate[] getLocalCertificates() { return null; }
                    public Certificate[] getServerCertificates() { return new Certificate[0]; }
                    public void connect() {}
                    public void disconnect() {}
                    public boolean usingProxy() { return false; }
                };
            }
            return new HttpURLConnection(url) {
                public int getResponseCode() { return reply.respond(this); }
                public String getHeaderField(String name) { return reply.header(name); }
                public InputStream getInputStream() { return new ByteArrayInputStream(reply.body); }
                public void connect() {}
                public void disconnect() {}
                public boolean usingProxy() { return false; }
            };
        }
    }

    private static Discovery.Result check(String name, Wifi wifi, boolean seeking, boolean alternate,
                                          String entry, boolean online, String... order) {
        Discovery.Result result = Discovery.inspect(wifi, seeking, alternate);
        if (!Objects.equals(entry, result.entry) || online != result.online) {
            throw new AssertionError(name + " got entry=" + result.entry + " online=" + result.online
                    + " probes=" + wifi.calls);
        }
        if ((!seeking && wifi.calls.contains(PRIMARY))
                || (order.length > 0 && !wifi.calls.equals(Arrays.asList(order)))) {
            throw new AssertionError(name + " unexpected probe order " + wifi.calls);
        }
        cases++;
        return result;
    }

    private static void step(Verification verification, Discovery.Result result, Verification.Step expected) {
        Verification.Step actual = verification.accept(result);
        if (actual != expected) throw new AssertionError("Case " + (cases + 1)
                + " expected " + expected + ", got " + actual);
        cases++;
    }

    public static void main(String[] args) {
        Discovery.Result portal = check("Gateway takes priority", new Wifi(PORTAL, CONNECT, PROOF, PROOF),
                true, false, GATEWAY, false, PRIMARY);
        check("Fallback gateway", new Wifi(TIMEOUT, PORTAL, PROOF, PROOF),
                true, false, GATEWAY, false, PRIMARY, MSFT);
        check("Already online", new Wifi(TIMEOUT, CONNECT, PROOF, PROOF),
                true, false, null, true, PRIMARY, MSFT, BAIDU);
        Discovery.Result failed = check("HTTP alone", new Wifi(TIMEOUT, CONNECT, TIMEOUT, TIMEOUT),
                true, false, null, false, PRIMARY, MSFT, BAIDU, BING);
        Discovery.Result first = check("Recheck", new Wifi(PORTAL, CONNECT, PROOF, PROOF),
                false, false, null, true, BAIDU, MSFT);
        Discovery.Result second = check("Alternate recheck", new Wifi(PORTAL, CONNECT, PROOF, PROOF),
                false, true, null, true, BING, MSFT);
        check("First HTTPS probe timed out", new Wifi(PORTAL, CONNECT, TIMEOUT, PROOF),
                false, false, null, true, BAIDU, BING, MSFT);
        Discovery.Result captive = check("Portal after TLS proof", new Wifi(PORTAL, PORTAL, PROOF, PROOF),
                false, false, GATEWAY, false, BAIDU, MSFT);
        check("Unknown redirect after TLS proof", new Wifi(PORTAL, redirect(OTHER), PROOF, PROOF),
                false, true, null, false, BING, MSFT);
        check("Unknown redirect during discovery", new Wifi(TIMEOUT, redirect(OTHER), PROOF, PROOF),
                true, false, null, false);
        check("Unknown primary redirect", new Wifi(redirect(OTHER), CONNECT, PROOF, PROOF),
                true, false, null, false);
        Reply authRequired = new Reply(511, null, "text/html", "");
        check("Network authentication required", new Wifi(PORTAL, authRequired, PROOF, PROOF),
                false, false, null, false, BAIDU, MSFT);
        Reply login = new Reply(200, null, "text/html", "<html>Microsoft Connect Test</html>");
        check("Intercepted HTTP body", new Wifi(PORTAL, login, PROOF, PROOF),
                false, false, null, false, BAIDU, MSFT);
        Reply script = new Reply(200, null, "text/html",
                "<script>window.location.href='" + GATEWAY + "';</script>");
        check("Script gateway after TLS proof", new Wifi(PORTAL, script, PROOF, PROOF),
                false, false, GATEWAY, false, BAIDU, MSFT);
        check("Alternate host fallback", new Wifi(PORTAL, CONNECT, PROOF, TIMEOUT),
                false, true, null, true, BING, BAIDU, MSFT);

        Reply[] invalid = {
                TIMEOUT, plain(""), CONNECT, plain("Banner says User-agent: *"),
                plain("User-agent:   \n"), new Reply(200, null, "text/html", "<html>\n" + ROBOTS + "</html>"),
                new Reply(503, null, "text/plain", ROBOTS),
                new Reply(204, null, "text/plain", ""), redirect(OTHER), PORTAL
        };
        for (int i = 0; i < invalid.length; i++) {
            check("No HTTPS proof " + i, new Wifi(PORTAL, CONNECT, invalid[i], invalid[i]),
                    false, false, null, false);
        }

        Verification v = new Verification();
        step(v, failed, Verification.Step.WAIT);
        step(v, first, Verification.Step.CONFIRM);
        step(v, portal, Verification.Step.OPEN);
        step(v, first, Verification.Step.CONFIRM);
        step(v, captive, Verification.Step.WAIT);
        step(v, portal, Verification.Step.WAIT);
        step(v, first, Verification.Step.CONFIRM);
        step(v, failed, Verification.Step.WAIT);
        step(v, second, Verification.Step.CONFIRM);
        step(v, first, Verification.Step.ONLINE);

        // A new connection cannot inherit proof or an open page from the previous attempt.
        Verification next = new Verification();
        step(next, first, Verification.Step.CONFIRM);
        step(next, portal, Verification.Step.OPEN);
        step(next, first, Verification.Step.CONFIRM);
        step(next, second, Verification.Step.ONLINE);
        System.out.println("Passed " + cases + " offline reconnect cases.");
    }
}

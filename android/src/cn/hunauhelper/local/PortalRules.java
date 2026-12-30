package cn.hunauhelper.local;

import java.net.URI;
import java.net.URISyntaxException;
import java.util.regex.Pattern;

/** URL policy for the top-level WebView. No DNS resolution or redirects here. */
final class PortalRules {
    private static final String LABEL = "[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";
    private static final Pattern HOST = Pattern.compile(LABEL + "(?:\\." + LABEL + ")*");
    private static final Pattern OCTET = Pattern.compile("0|[1-9][0-9]{0,2}");
    private static final Pattern PORTAL = Pattern.compile(
            "^/(?:eportal|portal|login)(?:[./]|$)", Pattern.CASE_INSENSITIVE);

    private PortalRules() {}

    // The caller must check the current main document immediately before filling.
    static boolean trusted(String url) {
        URI uri = parse(url);
        return uri != null && "https".equalsIgnoreCase(uri.getScheme())
                && "sso.hunau.edu.cn".equalsIgnoreCase(uri.getHost());
    }

    static boolean allowed(String url) {
        if ("http://1.2.3.4/".equals(url)
                || "http://www.msftconnecttest.com/connecttest.txt".equals(url)) {
            return true;
        }
        URI uri = parse(url);
        if (uri == null) return false;
        String host = uri.getHost().toLowerCase(java.util.Locale.ROOT);
        if (host.equals("hunau.edu.cn") || host.endsWith(".hunau.edu.cn")) return true;
        if (!privateGateway(host)) return false;

        // Keep the gateway path literal. Encoded parameters belong in the query.
        String path = uri.getRawPath();
        return PORTAL.matcher(path).find() && path.indexOf('%') < 0
                && path.equals(uri.normalize().getRawPath());
    }

    private static URI parse(String url) {
        if (url == null || url.length() > 4096 || url.indexOf('\\') >= 0) return null;
        try {
            URI uri = new URI(url).parseServerAuthority();
            boolean https = "https".equalsIgnoreCase(uri.getScheme());
            if (!https && !"http".equalsIgnoreCase(uri.getScheme())) return null;
            String host = uri.getHost();
            if (host == null || host.length() > 253 || !HOST.matcher(host).matches()) return null;
            // Reconstruct the only two valid authorities. This excludes even an
            // empty userinfo, an empty port, and non-canonical port spellings.
            String authority = uri.getRawAuthority();
            if (!host.equals(authority) && !(host + (https ? ":443" : ":80")).equals(authority)) {
                return null;
            }
            return uri;
        } catch (URISyntaxException invalid) {
            return null;
        }
    }

    private static boolean privateGateway(String host) {
        String[] parts = host.split("\\.", -1);
        if (parts.length != 4) return false;
        int[] ip = new int[4];
        for (int i = 0; i < parts.length; i++) {
            if (!OCTET.matcher(parts[i]).matches()) return false;
            ip[i] = Integer.parseInt(parts[i]);
            if (ip[i] > 255) return false;
        }
        return ip[0] == 10
                || (ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31)
                || (ip[0] == 192 && ip[1] == 168);
    }
}

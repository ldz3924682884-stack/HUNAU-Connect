package cn.hunauhelper.local;

/** Offline fixtures. Only the parser is invoked, never a network method. */
public final class DiscoveryTest {
    private static final String SSO = "https://sso.hunau.edu.cn/login";
    private static final String GATEWAY = "http://10.0.0.1/eportal/login_sso.jsp";
    private static int cases;

    private static void check(String expected, int code, String location, String body) {
        String found = Discovery.parse(code, location, body);
        if (expected == null ? found != null : !expected.equals(found)) {
            throw new AssertionError("Case " + (cases + 1) + " expected " + expected + ", got " + found);
        }
        cases++;
    }

    public static void main(String[] args) {
        String script = "<script>window.location.href = '" + GATEWAY + "';</script>";
        for (int code : new int[]{301, 302, 303, 307, 308}) {
            check(SSO, code, "  " + SSO + " ", script);
        }
        for (int code : new int[]{100, 204, 300, 304, 305, 306, 401, 404, 500}) {
            check(null, code, SSO, script);
        }
        check(GATEWAY, 302, GATEWAY, null);
        check(null, 302, null, script);
        check(null, 302, "/login", null);
        check(null, 302, SSO + "\r\nLocation: " + GATEWAY, null);
        check(null, 302, "http://1.2.3.4/", null);
        check(null, 302, "http://www.msftconnecttest.com/connecttest.txt", null);
        check(null, 302, "https://sso.hunau.edu.cn.example.org/", null);
        check(null, 302, "https://admin@sso.hunau.edu.cn/", null);
        check(null, 302, "http://192.168.1.1/admin", null);

        check(null, 200, SSO, null);
        check(null, 200, null, "Microsoft Connect Test");
        check(GATEWAY, 200, null, script);
        check(SSO, 200, null, "location = \"" + SSO + "\"");
        check(SSO, 200, null, "window.location.replace( '" + SSO + "' );");
        check(SSO, 200, null, "<META HTTP-EQUIV=Refresh CONTENT=\"0; URL='" + SSO + "'\">");
        check(GATEWAY + "?a=1&b=2", 200, null,
                "<meta content='1; url=" + GATEWAY + "?a=1&amp;b=2' http-equiv='refresh'>");
        check(null, 200, null, "<meta content='0;url=" + SSO + "'>");
        check(null, 200, null, "<a href='" + SSO + "'>url=" + SSO + "</a>");
        check(null, 200, null, "location.href = '" + SSO + "' + extra;");
        check(null, 200, null, "location.replace(window.redirectUrl)");
        check(null, 200, null, "location = 'http://1.2.3.4/'");
        check(null, 200, null, "location = 'http://10.0.0.1/settings'");
        check(null, 200, null, "location = 'https://example.org/'");
        check(null, 200, null, "<meta http-equiv='refresh' content='0;URL=javascript:alert(1)'>");
        check(null, 200, null, script + new String(new char[32768]));
        check(null, 200, null, script + new String(new char[12000]).replace('\0', '\u6821'));
        check(GATEWAY, 200, null, new String(new char[32768 - script.length()]) + script);
        System.out.println("Passed " + cases + " offline Discovery cases.");
    }
}

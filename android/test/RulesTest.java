package cn.hunauhelper.local;

/** Run with a plain JDK. No Android runtime, network or -ea flag is required. */
public final class RulesTest {
    private static int cases;

    private static void check(boolean allow, boolean fill, String... urls) {
        for (String url : urls) {
            boolean actualAllow = PortalRules.allowed(url);
            boolean actualFill = PortalRules.trusted(url);
            if (allow != actualAllow || fill != actualFill) {
                throw new AssertionError("URL " + url + " expected allowed=" + allow
                        + ", trusted=" + fill + " but got " + actualAllow + ", " + actualFill);
            }
            cases++;
        }
    }

    public static void main(String[] args) {
        check(true, true,
                "https://sso.hunau.edu.cn",
                "HTTPS://SSO.HuNau.edu.CN:443/",
                "https://sso.hunau.edu.cn/login?service=http%3A%2F%2F10.0.0.1%2Feportal#form");

        check(true, false,
                "http://sso.hunau.edu.cn:80/",
                "https://hunau.edu.cn/",
                "http://HUNAU.EDU.CN/",
                "https://another.sso.hunau.edu.cn:443/",
                "https://non-sso.hunau.edu.cn/?next=https://sso.hunau.edu.cn/",
                "http://1.2.3.4/",
                "http://www.msftconnecttest.com/connecttest.txt",
                "http://10.0.0.1/eportal/login_sso.jsp?service=https%3A%2F%2Fsso.hunau.edu.cn",
                "http://10.255.255.255:80/eportal/",
                "https://172.16.0.1:443/portal",
                "http://172.31.255.254/login",
                "http://192.168.1.1/Login.jsp?x=1",
                "https://192.168.0.254/PORTAL/index.html#top");

        check(false, false,
                null, "", "//sso.hunau.edu.cn", "sso.hunau.edu.cn",
                "file://sso.hunau.edu.cn/", "javascript:alert(1)", "about:blank",
                "https:sso.hunau.edu.cn", "https:////sso.hunau.edu.cn/",
                "https://hunau.edu.cn.example.org/", "https://fakehunau.edu.cn/",
                "https://sso.hunau.edu.cn./", "https://.hunau.edu.cn/",
                "https://sso..hunau.edu.cn/", "https://-bad.hunau.edu.cn/",
                "https://sso.hunau.edu.cn@other.test/", "https://other.test@sso.hunau.edu.cn/",
                "https://@sso.hunau.edu.cn/", "https://sso.hunau.edu.cn:443@hunau.edu.cn/",
                "https://sso.hunau.edu.cn:80/", "http://sso.hunau.edu.cn:443/",
                "https://sso.hunau.edu.cn:0443/", "https://sso.hunau.edu.cn:/",
                "https://sso.hunau.edu.cn:4433/", "https://sso.hunau.edu.cn:99999999999/",
                "https://sso%2ehunau.edu.cn/", "https://sso.hunau.edu.cn%2f@other.test/",
                "https://other.test\\@sso.hunau.edu.cn/", "https://sso.hunau.edu.cn\\other.test/",
                " https://sso.hunau.edu.cn/", "https://sso.hunau.edu.cn/\n",
                "https://sso.hu\tnau.edu.cn/", "https://\u017fso.hunau.edu.cn/",
                "https://sso.hunau.edu.cn/%xx", "https://sso.hunau.edu.cn/" + new String(new char[4096]).replace('\0', 'x'));

        check(false, false,
                "https://1.2.3.4/", "http://1.2.3.4/login", "http://1.2.3.4/?q=1",
                "http://www.msftconnecttest.com/connecttest.txt#x",
                "http://www.msftconnecttest.com:80/connecttest.txt",
                "http://172.15.255.255/login", "http://172.32.0.0/login",
                "http://192.169.0.1/portal", "http://169.254.0.1/portal",
                "http://127.0.0.1/login", "http://[::1]/login", "http://[::ffff:10.0.0.1]/login",
                "http://010.0.0.1/login", "http://10.00.0.1/login",
                "http://10.0.0.256/login", "http://10.0.1/login", "http://167772161/login",
                "http://0x0a.0.0.1/login", "http://10.0.0.1.example.org/login",
                "http://10.0.0.1:8080/login", "http://10.0.0.1/",
                "http://10.0.0.1/admin?path=/login", "http://10.0.0.1/loginElse",
                "http://10.0.0.1/eportal/../admin", "http://10.0.0.1/eportal/%2e%2e/admin",
                "http://10.0.0.1/portal%2fadmin");

        System.out.println("Passed " + cases + " PortalRules cases.");
    }
}

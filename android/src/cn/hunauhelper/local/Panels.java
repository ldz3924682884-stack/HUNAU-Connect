package cn.hunauhelper.local;

import android.app.Activity;
import android.content.Context;
import android.graphics.*;
import android.graphics.drawable.*;
import android.text.*;
import android.view.*;
import android.widget.*;

/** Phone layout in density-independent units. No state for the password fields is persisted. */
final class Panels {
    static final int MINT=0xfff1f7f4, GREEN=0xff006b59, INK=0xff103c34,
            SOFT=0xff506c65, WHITE=Color.WHITE, PALE=0xffddf3e9;
    final Activity host;
    final FrameLayout root;
    LinearLayout stack, card;
    int dp(float n) {return Math.round(host.getResources().getDisplayMetrics().density*n);}
    Panels(Activity a) {
        host=a;
        root=new FrameLayout(a);
        root.setBackgroundColor(MINT);
        root.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        if(android.os.Build.VERSION.SDK_INT>=30){
            a.getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,i)->{
                Insets b=i.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                v.setPadding(b.left,b.top,b.right,b.bottom);
                return WindowInsets.CONSUMED;
            });
            a.getWindow().getDecorView();
            a.getWindow().getInsetsController().setSystemBarsAppearance(
                    WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS,
                    WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS);
        }
        a.setContentView(root);
    }
    GradientDrawable shape(int color,int radius,int edge) {
        GradientDrawable d=new GradientDrawable();
        d.setColor(color); d.setCornerRadius(dp(radius));
        if(edge!=0) d.setStroke(dp(1),edge);
        return d;
    }
    LinearLayout col(){ LinearLayout l=new LinearLayout(host);l.setOrientation(LinearLayout.VERTICAL);return l; }
    LinearLayout row(){ LinearLayout l=new LinearLayout(host);l.setGravity(Gravity.CENTER_VERTICAL);return l; }
    void add(LinearLayout box,View item,int gap,int height){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,height==-2?-2:dp(height));
        p.topMargin=dp(gap);box.addView(item,p);
    }
    TextView label(String txt,int size,int c,boolean bold){
        TextView t=new TextView(host);
        t.setText(txt);t.setTextSize(size);t.setTextColor(c);t.setIncludeFontPadding(false);
        t.setLineSpacing(dp(2),1.06f);
        if(bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }
    Button button(String text,boolean primary,Runnable action) {
        Button b=new Button(host);
        b.setAllCaps(false); b.setText(text);b.setTextSize(16);
        b.setTextColor(primary?WHITE:GREEN); b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setStateListAnimator(null); b.setMinHeight(dp(50));b.setMinimumHeight(dp(50));
        b.setPadding(dp(12),dp(9),dp(12),dp(9));
        b.setBackground(new RippleDrawable(android.content.res.ColorStateList.valueOf(0x33000000),
                shape(primary?GREEN:PALE,15,0),null));
        b.setOnClickListener(v->action.run());return b;
    }
    Button link(String txt,Runnable action){
        Button b=button(txt,false,action);
        b.setBackgroundResource(android.R.drawable.list_selector_background);
        b.setTextSize(14);b.setMinWidth(dp(56));b.setMinimumWidth(dp(56));
        return b;
    }
    EditText field(String title,String hint,boolean pwd){
        add(card,label(title,14,INK,true),pwd?18:0,-2);
        EditText e=new EditText(host);e.setSingleLine(true);
        e.setHint(hint);e.setHintTextColor(0xff6a837c); e.setTextColor(INK); e.setTextSize(16);
        e.setSaveEnabled(false);e.setFreezesText(false);
        e.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS|
                (pwd?InputType.TYPE_TEXT_VARIATION_PASSWORD:InputType.TYPE_TEXT_VARIATION_NORMAL));
        e.setImeOptions((pwd?android.view.inputmethod.EditorInfo.IME_ACTION_DONE:
                android.view.inputmethod.EditorInfo.IME_ACTION_NEXT)|
                android.view.inputmethod.EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        e.setMinHeight(dp(52));e.setPadding(dp(14),dp(10),dp(14),dp(10));
        StateListDrawable bg=new StateListDrawable();
        bg.addState(new int[]{android.R.attr.state_focused},shape(0xfff7fcf9,13,GREEN));
        bg.addState(new int[]{},shape(0xfff6faf8,13,0xffd6e6de));
        e.setBackground(bg);add(card,e,8,-2);return e;
    }
    void screen(String title,String intro) {
        root.removeAllViews();
        ScrollView scroll=new ScrollView(host);scroll.setFillViewport(true);root.addView(scroll);
        FrameLayout frame=new FrameLayout(host);scroll.addView(frame,new ScrollView.LayoutParams(-1,-2));
        stack=col();stack.setPadding(dp(21),dp(26),dp(21),dp(24));
        frame.addView(stack,new FrameLayout.LayoutParams(Math.min(dp(520),host.getResources().getDisplayMetrics().widthPixels),-2,Gravity.TOP|Gravity.CENTER_HORIZONTAL));
        frame.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob)->{
            if(r>l && stack.getParent()==frame){
                int w=Math.min(dp(520),r-l);
                if(stack.getLayoutParams().width!=w){stack.getLayoutParams().width=w;stack.requestLayout();}
            }
        });
        LinearLayout brand=row();
        ImageView icon=new ImageView(host);icon.setImageResource(R.drawable.signal);
        icon.setBackground(shape(GREEN,14,0));icon.setScaleType(ImageView.ScaleType.CENTER_CROP);
        icon.setScaleX(1f);brand.addView(icon,new LinearLayout.LayoutParams(dp(46),dp(46)));
        TextView name=label("HUNAU",19,INK,true);name.setLetterSpacing(.08f);name.setPadding(dp(12),0,0,0);
        brand.addView(name,new LinearLayout.LayoutParams(0,-2,1));
        TextView badge=label("校园网助手",13,GREEN,true);badge.setBackground(shape(PALE,20,0));
        badge.setPadding(dp(13),dp(7),dp(13),dp(7));brand.addView(badge);
        add(stack,brand,0,-2);
        add(stack,label(title,29,INK,true),30,-2);
        add(stack,label(intro,15,SOFT,false),10,-2);
        card=col();card.setBackground(shape(WHITE,24,0xffdfece6));card.setPadding(dp(20),dp(22),dp(20),dp(20));
        add(stack,card,24,-2);
    }
    void note(String title,String detail){
        LinearLayout info=row();
        View dot=new View(host);dot.setBackground(shape(GREEN,5,0));info.addView(dot,new LinearLayout.LayoutParams(dp(8),dp(8)));
        TextView t=label(title,14,GREEN,true);t.setPadding(dp(8),0,0,0); info.addView(t);
        add(stack,info,24,-2);add(stack,label(detail,13,SOFT,false),7,-2);
    }
}

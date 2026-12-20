using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Lilt {
    // Render only the Devanagari runs, preserving other scripts, line breaks and timing.
    internal static class RomanUrdu {
        static readonly Regex words=new Regex(@"[ऀ-ॣॱ-ॿ][ऀ-ॣॱ-ॿ\u200c\u200d]*",RegexOptions.Compiled);
        const string consonants="कखगघङचछजझञटठडढणतथदधनपफबभमयरलवशषसहळ";
        static readonly string[] sounds={"k","kh","g","gh","ng","ch","chh","j","jh","ny","t","th","d","dh","n",
            "t","th","d","dh","n","p","ph","b","bh","m","y","r","l","v","sh","sh","s","h","l"};
        static readonly Dictionary<char,string> vowels=new Dictionary<char,string> {
            {'अ',"a"},{'आ',"aa"},{'इ',"i"},{'ई',"ee"},{'उ',"u"},{'ऊ',"oo"},{'ऋ',"ri"},{'ए',"e"},
            {'ऐ',"ai"},{'ओ',"o"},{'औ',"au"},{'ऑ',"o"},{'ऍ',"e"},{'ा',"aa"},{'ि',"i"},{'ी',"ee"},
            {'ु',"u"},{'ू',"oo"},{'ृ',"ri"},{'े',"e"},{'ै',"ai"},{'ो',"o"},{'ौ',"au"},{'ॉ',"o"},{'ॅ',"e"},
            {'ॆ',"e"},{'ॊ',"o"},{'ॐ',"om"},{'ः',"h"},{'ऽ',"'"}
        };
        static readonly Dictionary<char,string> dotted=new Dictionary<char,string> {
            {'क',"q"},{'ख',"kh"},{'ग',"gh"},{'ज',"z"},{'ड',"r"},{'ढ',"rh"},{'फ',"f"},{'य',"y"}
        };
        // Common Hindi/Urdu spellings where a literal reading sounds unnatural.
        static readonly Dictionary<string,string> common=new Dictionary<string,string> {
            {"मैं","main"},{"में","mein"},{"हूँ","hoon"},{"हूं","hoon"},{"है","hai"},{"हैं","hain"},
            {"नहीं","nahi"},{"नही","nahi"},{"कहीं","kahin"},{"यहीं","yahin"},{"वहीं","wahin"},
            {"वह","woh"},{"वो","woh"},{"यह","yeh"},{"ये","ye"},{"भी","bhi"},{"ही","hi"},
            {"कोई","koi"},{"क्यों","kyun"},{"क्यूँ","kyun"},{"क्योंकि","kyunki"},{"क्या","kya"},
            {"मेरा","mera"},{"तेरा","tera"},{"मेरी","meri"},{"तेरी","teri"},{"तू","tu"},{"की","ki"},
            {"मुझे","mujhe"},{"तुझे","tujhe"},{"हमें","humein"},{"तुम्हें","tumhein"},{"उन्हें","unhein"},
            {"मुझसे","mujhse"},{"तुझसे","tujhse"},{"सबसे","sabse"},{"अपने","apne"},{"अपनी","apni"},
            {"अपना","apna"},{"सपने","sapne"},{"सपना","sapna"},{"कैसे","kaise"},{"ऐसे","aise"},
            {"गया","gaya"},{"गयी","gayi"},{"गई","gayi"},{"गए","gaye"},{"आया","aaya"},{"आयी","aayi"},
            {"किया","kiya"},{"दिया","diya"},{"लिया","liya"},{"पिया","piya"},{"हुआ","hua"},{"हुई","hui"},
            {"हवा","hawa"},{"जहाँ","jahaan"},{"कहाँ","kahaan"},{"यहाँ","yahaan"},{"वहाँ","wahaan"},
            {"रहा","raha"},{"रही","rahi"},{"कह","keh"},{"कहना","kehna"},{"रह","reh"},{"रहना","rehna"},
            {"पहले","pehle"},{"पहली","pehli"},{"पहला","pehla"},{"बहुत","bohat"},{"और","aur"},{"एक","ek"},
            {"प्यार","pyaar"},{"इश्क़","ishq"},{"इश्क","ishq"},{"मोहब्बत","mohabbat"},{"खुदा","khuda"},
            {"ख़ुदा","khuda"},{"खुद","khud"},{"दिल","dil"},{"दुनिया","duniya"},{"साथ","saath"},
            {"ज़िंदगी","zindagi"},{"जिंदगी","zindagi"},{"ज़िन्दगी","zindagi"},{"जिन्दगी","zindagi"},
            {"आँखें","aankhein"},{"आंखें","aankhein"},{"आँखों","aankhon"},{"आंखों","aankhon"},
            {"रात","raat"},{"साँस","saans"},{"बातें","baatein"},{"खिड़की","khirki"},{"खुशी","khushi"},
            {"अच्छा","achha"},{"अच्छी","achhi"},{"अच्छे","achhe"},{"चाहे","chaahe"},{"दिल्ली","dilli"},
            {"वाला","wala"},{"वाली","wali"},{"वाले","wale"},{"वादा","waada"},{"वक्त","waqt"},{"वक़्त","waqt"}
        };

        public static string Render(string text) {
            if(string.IsNullOrEmpty(text) || !Regex.IsMatch(text,@"[\u0900-\u097f]")) return text;
            string result=words.Replace(text,match=>Word(match.Value));
            return Regex.Replace(result,@"[०-९]",m=>((char)('0'+m.Value[0]-'०')).ToString()).Replace('।','.').Replace('॥','.');
        }
        static string Word(string raw) {
            string word=raw.Normalize(NormalizationForm.FormC).Replace("\u200d","").Replace("\u200c","");
            string sound;
            if(common.TryGetValue(word,out sound)) return sound;
            var output=new StringBuilder();
            bool previousVowel=false;
            for(int i=0;i<word.Length;i++) {
                char c=word[i];
                int index=consonants.IndexOf(c);
                if(index>=0) {
                    sound=sounds[index];
                    if(i+1<word.Length && word[i+1]=='़') {
                        if(!dotted.TryGetValue(c,out sound)) sound=sounds[index];
                        i++;
                    }
                    output.Append(sound);
                    if(i+1<word.Length && word[i+1]=='्') {
                        i++; previousVowel=false; continue;
                    }
                    if(i+1<word.Length && vowels.TryGetValue(word[i+1],out sound) && word[i+1]>='ा') {
                        if(i>0 && i+2==word.Length && !previousVowel && word[i+1]=='ा') sound="a";
                        if(i>0 && i+2==word.Length && word[i+1]=='ी') sound="i";
                        output.Append(sound); i++; previousVowel=true; continue;
                    }
                    // Drop final schwa and the medial schwa before a pronounced syllable (kar-na).
                    bool medial=previousVowel && i+2<word.Length && consonants.IndexOf(word[i+1])>=0 &&
                        (word[i+2]>='ा' && word[i+2]<='ौ' || consonants.IndexOf(word[i+2])>=0);
                    previousVowel=!medial && (i+1<word.Length || word.Length==1);
                    if(previousVowel) output.Append('a');
                } else if(c=='ं' || c=='ँ' || c=='ऀ') {
                    output.Append(i+1<word.Length && "पफबभम".IndexOf(word[i+1])>=0 ? 'm' : 'n');
                    previousVowel=false;
                } else if(vowels.TryGetValue(c,out sound)) {
                    output.Append(sound); previousVowel=true;
                } else if(c!='्' && c!='़') output.Append(c);
            }
            return output.ToString();
        }
    }
}

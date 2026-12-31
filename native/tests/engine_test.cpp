#include "nexonic_torrent.h"
#include <nlohmann/json.hpp>
#include <openssl/evp.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <thread>
#include <chrono>
#include <stdexcept>
#include <memory>
using json = nlohmann::json;
namespace fs = std::filesystem;
using namespace std::chrono_literals;
struct Context {
    void* p;
    explicit Context(fs::path const& state, json extra=json::object()) {
        auto config = json{{"state_dir",state.u8string()},{"dht",false},{"allow_local_peers",true},{"listen","127.0.0.1:0"}};
        config.update(extra); auto value=config.dump();
        p=ndm_torrent_create(value.c_str()); if (!p) throw std::runtime_error("Native context initialization failed");
    }
    ~Context() { ndm_torrent_destroy(p); }
    json call(json value, bool success=true) {
        auto text=value.dump(); char* data=ndm_torrent_call(p,text.c_str()); if (!data) throw std::runtime_error("No native response");
        auto result=json::parse(data); ndm_torrent_free(data);
        if (success && !result.value("ok",false)) throw std::runtime_error(result.dump());
        if (!success && result.value("ok",false)) throw std::runtime_error("Unsafe action unexpectedly succeeded");
        return result;
    }
};
void require(bool condition, std::string const& message) { if (!condition) throw std::runtime_error(message); }
template<class P> json until(Context& c, std::string const& id, P predicate, int seconds=35) {
    auto end=std::chrono::steady_clock::now()+std::chrono::seconds(seconds); json last;
    do {
        last=c.call({{"action","status"},{"id",id}});
        if (last.value("state","")=="failed") throw std::runtime_error(last.dump());
        if (predicate(last)) return last;
        std::this_thread::sleep_for(50ms);
    } while(std::chrono::steady_clock::now()<end);
    last.erase("metainfo");
    throw std::runtime_error("Native transfer timeout: "+last.dump());
}
std::string hash(fs::path const& p) {
    std::ifstream in(p,std::ios::binary); auto context=EVP_MD_CTX_new(); EVP_DigestInit_ex(context,EVP_sha256(),nullptr);
    char buffer[65536]; while(in) { in.read(buffer,sizeof(buffer)); if(in.gcount()) EVP_DigestUpdate(context,buffer,std::size_t(in.gcount())); }
    unsigned char bytes[32]; unsigned n=0; EVP_DigestFinal_ex(context,bytes,&n); EVP_MD_CTX_free(context);
    static char const* hex="0123456789abcdef"; std::string out; for(unsigned i=0;i<n;++i) {out+=hex[bytes[i]>>4];out+=hex[bytes[i]&15];} return out;
}
int main() {
    auto base=fs::canonical(fs::temp_directory_path())/fs::path("nexonic-torrent-"+std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    auto torrent_name = std::string(u8"Legal-試験");
    auto seed_tree = base/"seed"/fs::u8path(torrent_name);
    try {
        fs::create_directories(seed_tree);
        for(auto [name,size]:std::vector<std::pair<std::string,int>>{{"selected.bin",4*1024*1024},{"skipped.bin",16384}}) {
            std::ofstream out(seed_tree/name,std::ios::binary); for(int i=0;i<size;++i) out.put(char(i%251));
        }
        {
        // libtorrent opens its listen socket asynchronously, so the port can still be 0 right after seeding starts. On a
        // busy CI machine the socket now and then never opens; a fresh seeder session then gets a new one. Windows also keeps
        // whole blocks of its automatic ports for itself (UDP then fails with "forbidden by its access permissions"), and the
        // next automatic port is usually in the same block, so later attempts ask for ports far apart from it.
        std::unique_ptr<Context> seeder; json meta, seeding; int port=0; std::string listen_error;
        for (int attempt=0; attempt<6 && port<=0; ++attempt) {
            seeder.reset();
            auto wanted=attempt==0?0:18000+int(std::chrono::steady_clock::now().time_since_epoch().count()/1000%1000)+attempt*4000;
            seeder=std::make_unique<Context>(base/("seed-state-"+std::to_string(attempt)),json::object({{"listen","127.0.0.1:"+std::to_string(wanted)}}));
            auto& seed=*seeder;
            auto created=seed.call({{"action","create_torrent"},{"path",seed_tree.u8string()}});
            meta=created.at("metainfo");
            seed.call({{"action","add"},{"id","seed"},{"preview",false},{"metainfo",meta},{"destination",(base/"seed").u8string()},{"seed",true},{"ratio_limit",0},{"upload_limit",0}});
            seed.call({{"action","resume"},{"id","seed"}});
            seeding=until(seed,"seed",[](json const& x){return x["state"]=="seeding";});
            for (auto end=std::chrono::steady_clock::now()+10s; port<=0 && std::chrono::steady_clock::now()<end;) {
                auto listed=seed.call({{"action","list"}});
                port=listed.value("listen_port",0); listen_error=listed.value("listen_error",std::string());
                if (port<=0) std::this_thread::sleep_for(100ms);
            }
            if (port<=0) std::cerr<<"Seeder had no listen port (attempt "<<attempt+1<<")"<<(listen_error.empty()?"":": "+listen_error)<<"\n";
        }
        require(port>0,"No peer port"+(listen_error.empty()?std::string():": "+listen_error));
        auto context=std::make_unique<Context>(base/"download-state");
        auto preview=context->call({{"action","add"},{"id","preview"},{"preview",true},{"metainfo",meta}});
        require(!preview.at("payload_complete").get<bool>(),"Metadata was incorrectly completed as content");
        require(preview.at("files").size()==2,"File preview is incomplete");
        // The order of files inside the torrent follows the file system's directory listing, which differs between
        // machines, so look up which index holds the file to download instead of assuming it is the first one.
        auto ends_with=[](std::string const& text, std::string const& tail){ return text.size()>=tail.size() && text.compare(text.size()-tail.size(),tail.size(),tail)==0; };
        int const selected=ends_with(preview["files"][0].value("path",std::string()),"selected.bin")?0:1;
        require(ends_with(preview["files"][selected].value("path",std::string()),"selected.bin"),"File preview has no selected.bin");
        auto const priorities=selected==0?json::array({7,0}):json::array({0,7});
        context->call({{"action","resume"},{"id","preview"}},false);
        context->call({{"action","remove"},{"id","preview"}});
        context->call({{"action","add"},{"id","magnet"},{"preview",true},{"source",seeding.at("magnet")}});
        context->call({{"action","connect_peer"},{"id","magnet"},{"port",port}});
        auto magnet=until(*context,"magnet",[](json const& x){return x["state"]=="preview";});
        require(magnet.at("files").size()==2 && !magnet.at("payload_complete").get<bool>(),"Magnet metadata preview failed");
        context->call({{"action","remove"},{"id","magnet"}});
#ifndef _WIN32
        {
            // #259: storage reached through a link (Android's /data/user/0 and /sdcard, /var on macOS and iOS) works, and
            // a shared download folder keeps its permissions; only the engine's own state folder is made owner-only.
            fs::create_directories(base/"real-parent"); fs::create_directory_symlink(base/"real-parent", base/"linked");
            fs::create_directories(base/"shared");
            fs::permissions(base/"shared", fs::perms::owner_all|fs::perms::group_read|fs::perms::group_exec|fs::perms::others_read|fs::perms::others_exec, fs::perm_options::replace);
            {
                Context linked(base/"linked"/"state");
                linked.call({{"action","add"},{"id","linked"},{"preview",false},{"metainfo",meta},{"destination",(base/"linked"/"files").u8string()},{"priorities",priorities}});
            }
            {
                Context shared(base/"shared-state");
                shared.call({{"action","add"},{"id","shared"},{"preview",false},{"metainfo",meta},{"destination",(base/"shared").u8string()},{"priorities",priorities}});
            }
            require(fs::is_directory(base/"real-parent"/"files"),"Download folder through a link was not created");
            require((fs::status(base/"shared").permissions() & fs::perms::others_read)!=fs::perms::none,"The download folder's permissions were changed");
            require((fs::status(base/"real-parent"/"state").permissions() & fs::perms::others_read)==fs::perms::none,"The engine state folder is not private");
        }
#endif
        context->call({{"action","add"},{"id","payload"},{"preview",false},{"metainfo",meta},{"destination",(base/"download").u8string()}, {"priorities",priorities},{"download_limit",256*1024}});
        context->call({{"action","resume"},{"id","payload"}});
        context->call({{"action","connect_peer"},{"id","payload"},{"port",port}});
        auto partial=until(*context,"payload",[](json const& x){return x.at("received").get<long long>()>65536;});
        require(!partial.at("payload_complete").get<bool>(),"Partial torrent was completed early");
        context->call({{"action","pause"},{"id","payload"}});
        context.reset(); // Flush and persist, then create a fresh native session (actual application restart).
        require(fs::exists(base/"download-state"/"torrent-payload.resume"),"Native checkpoint missing");
        context=std::make_unique<Context>(base/"download-state");
        auto restored=context->call({{"action","restore"},{"id","payload"}});
        require(restored["files"][selected]["priority"]==7 && restored["files"][1-selected]["priority"]==0,"Priorities lost after restart");
        // A task id becomes a file name in the state folder: "../" must never read outside it.
        for (auto bad : {"../../escape", "..", "a/b", ""})
            require(context->call({{"action","restore"},{"id",bad}},false).value("error",std::string())=="Invalid torrent task ID","Restore accepted a path as task ID");
        require(context->call({{"action","connect_peer"},{"id","payload"},{"port",70000}},false).value("error",std::string())=="Invalid peer port","Out-of-range peer port accepted");
        require(context->call({{"action","create_torrent"},{"path",(seed_tree/"selected.bin").u8string()},{"trackers",{"file:///etc/passwd"}}},false).value("error",std::string())=="Tracker must use HTTP, HTTPS or UDP","Bad tracker accepted");
        require(ndm_torrent_create(nullptr)==nullptr,"Missing settings were accepted");
        auto tuned=context->call({{"action","configure"},{"id","payload"},{"download_limit",0},{"trackers",{"http://127.0.0.1:9/announce"}},{"max_connections",40},{"max_uploads",4},{"sequential",true}});
        require(tuned["max_connections"]==40 && tuned["max_uploads"]==4 && tuned["sequential"]==true,"Connection settings were not applied");
        require(tuned["tracker_status"].size()==1 && tuned["piece_count"].get<int>()>0 && tuned.contains("connections") && tuned["piece_map"].is_array(),"Torrent details are missing");
        context->call({{"action","configure"},{"id","payload"},{"max_connections",0}},false);
        require(context->call({{"action","peers"},{"id","payload"}})["peers"].is_array(),"Peer list is missing");
        context->call({{"action","resume"},{"id","payload"}});
        context->call({{"action","connect_peer"},{"id","payload"},{"port",port}});
        auto done=until(*context,"payload",[](json const& x){return x["state"]=="complete";});
        auto downloaded=base/"download"/fs::u8path(torrent_name)/"selected.bin";
        auto expected=hash(seed_tree/"selected.bin");
        require(done.at("payload_complete").get<bool>() && hash(downloaded)==expected,"Final torrent payload hash mismatch");
        require(done["sha256"][torrent_name+"/selected.bin"]==expected,"Native final integrity report mismatch");
        // Count the selected file itself: when the skipped file shares a piece with it, that piece is fetched as well.
        require(done["files"][selected]["received"]==4*1024*1024 && done["received"].get<long long>()>=4*1024*1024,"Wrong selected payload progress");
        require(done["trackers"].size()==1,"Tracker changes were lost");
        require(done["pieces_done"].get<int>()>0 && done["max_connections"]==40,"Piece counts or connection settings are missing");
        context->call({{"action","reannounce"},{"id","payload"}});
        context->call({{"action","remove"},{"id","payload"}});
        require(fs::exists(downloaded),"Removing a torrent deleted user payload data");
        {
            auto good=json{{"state_dir",(base/"proxy-state").u8string()},{"dht",false},{"proxy",{{"type","socks5"},{"host","127.0.0.1"},{"port",9},{"username","u"},{"password","p"}}}}.dump();
            void* proxied=ndm_torrent_create(good.c_str()); require(proxied!=nullptr,"Proxy session failed to start"); ndm_torrent_destroy(proxied);
            auto bad=json{{"state_dir",(base/"proxy-bad").u8string()},{"proxy",{{"type","ftp"},{"host","x"},{"port",1}}}}.dump();
            void* refused=ndm_torrent_create(bad.c_str()); require(refused==nullptr,"Invalid proxy accepted"); if (refused) ndm_torrent_destroy(refused);
        }
        {
            // Adapter binding: a session held to the loopback adapter still reaches a peer on it.
            Context bound(base/"bound-state",{{"bind","127.0.0.1"}});
            bound.call({{"action","add"},{"id","bound"},{"preview",true},{"source",seeding.at("magnet")}});
            bound.call({{"action","connect_peer"},{"id","bound"},{"port",port}});
            until(bound,"bound",[](json const& x){return x["state"]=="preview";});
            // Blocklist: a peer inside a blocked range is never used, so no metadata arrives.
            Context blocked(base/"blocked-state",{{"blocklist",json::array({json::array({"127.0.0.0","127.255.255.255"})})}});
            blocked.call({{"action","add"},{"id","blocked"},{"preview",true},{"source",seeding.at("magnet")}});
            blocked.call({{"action","connect_peer"},{"id","blocked"},{"port",port}});
            std::this_thread::sleep_for(4s);
            require(blocked.call({{"action","status"},{"id","blocked"}})["state"]!="preview","A blocked peer was used");
            for (auto bad : {json{{"bind","a,b"}}, json{{"blocklist",json::array({json::array({"1.2.3.4","::1"})})}}, json{{"blocklist",json::array({json::array({"x","y"})})}}, json{{"blocklist","1.2.3.4"}}}) {
                auto config=json{{"state_dir",(base/"bad-net").u8string()},{"dht",false}}; config.update(bad); auto text=config.dump();
                void* refused=ndm_torrent_create(text.c_str()); require(refused==nullptr,"Invalid network setting accepted: "+bad.dump()); if (refused) ndm_torrent_destroy(refused);
            }
        }
        context->call({{"action","add"},{"id","../escape"},{"preview",true},{"metainfo",meta}},false);
        std::cout<<"PASS native libtorrent "<<ndm_torrent_version()<<": metadata, magnet, real peer transfer, pause/restart, file priorities, trackers, piece recheck, adapter binding, blocklist and SHA-256 "<<expected<<"\n";
        context.reset(); seeder.reset();
        } // All native contexts release files before cleanup.
        fs::remove_all(base);
        return 0;
    } catch(std::exception const& e) { std::cerr<<"FAIL "<<e.what()<<"\n"; std::error_code ignored; fs::remove_all(base,ignored); return 1; }
}

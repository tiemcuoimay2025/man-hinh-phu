// Windows SDK ABI shim. Rust owns the sample cadence and CPU/GPU calculations.
#include <windows.h>
#include <d3dkmthk.h>
static bool info(D3DKMT_HANDLE h,KMTQUERYADAPTERINFOTYPE type,void *p,UINT len) {
    D3DKMT_QUERYADAPTERINFO q={}; q.hAdapter=h;q.Type=type;q.pPrivateDriverData=p;q.PrivateDriverDataSize=len;
    return D3DKMTQueryAdapterInfo(&q)>=0;
}
extern "C" unsigned read_gpu(unsigned long long* nodes, unsigned long long* stats) {
    D3DKMT_ENUMADAPTERS en={};
    if (D3DKMTEnumAdapters(&en)<0) return 0;
    D3DKMT_ADAPTERINFO *best=nullptr;
    for(unsigned i=0;i<en.NumAdapters;i++){
        auto &a=en.Adapters[i];D3DKMT_SEGMENTSIZEINFO size={};D3DKMT_ADAPTERTYPE type={};
        if(info(a.hAdapter,KMTQAITYPE_ADAPTERTYPE,&type,sizeof(type)) && type.SoftwareDevice) continue;
        if(info(a.hAdapter,KMTQAITYPE_GETSEGMENTSIZE,&size,sizeof(size)) && (!best || size.DedicatedVideoMemorySize>stats[0])) {
            stats[0]=size.DedicatedVideoMemorySize;best=&a;
        }
    }
    unsigned count=0;
    if(best){
        D3DKMT_ADAPTER_PERFDATA d={};
        if(info(best->hAdapter,KMTQAITYPE_ADAPTERPERFDATA,&d,sizeof(d))){stats[2]=d.Temperature;stats[3]=d.FanRPM;}
        D3DKMT_QUERYSTATISTICS q={};q.AdapterLuid=best->AdapterLuid;q.Type=D3DKMT_QUERYSTATISTICS_ADAPTER;
        if(D3DKMTQueryStatistics(&q)>=0){
            unsigned seg=q.QueryResult.AdapterInformation.NbSegments;
            count=min(64U,q.QueryResult.AdapterInformation.NodeCount);
            for(unsigned i=0;i<seg;i++){
                q.Type=D3DKMT_QUERYSTATISTICS_SEGMENT;q.QuerySegment.SegmentId=i;
                if(D3DKMTQueryStatistics(&q)>=0 && !q.QueryResult.SegmentInformation.Aperture)
                    stats[1]+=q.QueryResult.SegmentInformation.BytesResident;
            }
            for(unsigned i=0;i<count;i++){
                q.Type=D3DKMT_QUERYSTATISTICS_NODE;q.QueryNode.NodeId=i;
                if(D3DKMTQueryStatistics(&q)>=0) nodes[i]=q.QueryResult.NodeInformation.GlobalInformation.RunningTime.QuadPart;
            }
        }
    }
    for(unsigned i=0;i<en.NumAdapters;i++){D3DKMT_CLOSEADAPTER close={en.Adapters[i].hAdapter}; D3DKMTCloseAdapter(&close);}
    return count;
}
